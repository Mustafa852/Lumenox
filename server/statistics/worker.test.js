import assert from "node:assert/strict";
import { test } from "node:test";
import { DatabaseSync } from "node:sqlite";
import { readFileSync } from "node:fs";
import worker, { MOST, read, week } from "./worker.js";

/** The part of Cloudflare's database that the worker uses, on a real SQLite in memory. */
function database() {
  const db = new DatabaseSync(":memory:");
  db.exec(readFileSync(new URL("./schema.sql", import.meta.url), "utf8"));
  const bound = (sql, values) => ({ run: () => db.prepare(sql).run(...values), all: async () => ({ results: db.prepare(sql).all(...values) }) });
  return { db, prepare: (sql) => ({ bind: (...values) => bound(sql, values) }), batch: async (all) => all.map((one) => one.run()) };
}

const report = { version: "2.15.0", windows: "11 26100", language: "tr", graphics: "NVIDIA GeForce RTX 5060 Laptop GPU", memory: "16 GB", device: "laptop", pages: ["Game", "Game", "Cleaner"] };
const post = (body) => new Request("https://x/v1/report", { method: "POST", body, headers: { "CF-Connecting-IP": "203.0.113.7" } });

test("a report only raises counters", async () => {
  const DB = database();
  for (let i = 0; i < 5; i++) assert.equal((await worker.fetch(post(JSON.stringify(report)), { DB })).status, 204);
  assert.equal((await worker.fetch(post(JSON.stringify({ version: "2.15.0", language: "en" })), { DB })).status, 204);
  const rows = DB.db.prepare("SELECT name, value, count FROM counts").all();
  const count = (name, value) => rows.find((row) => row.name === name && row.value === value)?.count;
  assert.equal(count("reports", "all"), 6);
  assert.equal(count("page", "Game"), 5);
  assert.equal(count("graphics", report.graphics), 5);
  assert.ok(!JSON.stringify(rows).includes("203.0.113.7"));
  const shown = await (await worker.fetch(new Request("https://x/v1/summary"), { DB })).json();
  assert.ok(shown.some((row) => row.value === "laptop"));
  assert.ok(!shown.some((row) => row.value === "en"), "a value only one person has is not shown");
});

test("anything unexpected is refused and counts nothing", async () => {
  const DB = database();
  const bad = ["", "[]", "null", "{}", '{"version":"1"}', "x".repeat(3000), ...[{ user: "ada" }, { graphics: "C:\\Users\\ada" }, { pages: ["Ada"] }, { pages: "Game" }, { __proto__x: 1 }, { memory: 16 }]
    .map((extra) => JSON.stringify({ version: "2.15.0", ...extra }))];
  for (const body of bad) assert.equal((await worker.fetch(post(body), { DB })).status, 400, body.slice(0, 60));
  assert.equal(DB.db.prepare("SELECT COUNT(*) AS n FROM counts").get().n, 0);
  assert.equal(read({ version: "2.15.0", constructor: "x" }), null);
  assert.equal((await worker.fetch(new Request("https://x/"), { DB })).status, 404);
});

test("a flood stops at the daily limit", async () => {
  const DB = database();
  DB.db.prepare("INSERT INTO days VALUES (?, ?)").run(new Date().toISOString().slice(0, 10), MOST - 1);
  assert.equal((await worker.fetch(post(JSON.stringify(report)), { DB })).status, 204);
  assert.equal((await worker.fetch(post(JSON.stringify(report)), { DB })).status, 503);
  assert.equal(DB.db.prepare("SELECT count FROM counts WHERE name = 'reports'").get().count, 1);
});

test("the week begins on Monday", () => {
  assert.equal(week(new Date("2027-01-03T23:59:00Z")), "2026-12-28");
  assert.equal(week(new Date("2027-01-04T00:00:00Z")), "2027-01-04");
});
