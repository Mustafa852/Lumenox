import assert from "node:assert/strict";
import { test } from "node:test";
import { DatabaseSync } from "node:sqlite";
import { readFileSync } from "node:fs";
import worker, { card, read, readMessage, week } from "./worker.js";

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
  DB.db.prepare("INSERT INTO days VALUES (?, ?)").run(new Date().toISOString().slice(0, 10), 1999);
  assert.equal((await worker.fetch(post(JSON.stringify(report)), { DB })).status, 204);
  assert.equal((await worker.fetch(post(JSON.stringify(report)), { DB })).status, 503);
  assert.equal(DB.db.prepare("SELECT count FROM counts WHERE name = 'reports'").get().count, 1);
});

test("the week begins on Monday", () => {
  assert.equal(week(new Date("2027-01-03T23:59:00Z")), "2026-12-28");
  assert.equal(week(new Date("2027-01-04T00:00:00Z")), "2027-01-04");
});

/** Sends feedback from an address and waits for what goes on after the answer. */
async function write(env, message, { address = "203.0.113.7", type = "application/json; charset=utf-8" } = {}) {
  const later = [];
  const body = typeof message === "string" ? message : JSON.stringify(message);
  const answer = await worker.fetch(new Request("https://x/v1/feedback", { method: "POST", body, headers: { "CF-Connecting-IP": address, "Content-Type": type } }),
    { WAIT: async () => {}, ...env }, { waitUntil: (work) => later.push(work) });
  await Promise.all(later);
  return answer.status;
}

/** Stands in for Discord and notes what arrives there. */
async function withDiscord(answers, work) {
  const real = globalThis.fetch;
  const got = [];
  globalThis.fetch = async (address, { body }) => {
    const status = answers.shift() ?? 204;
    if (status === 204) got.push({ address, card: JSON.parse(body.get("payload_json")), files: [...body.entries()].filter(([name]) => name.startsWith("files")).map(([, file]) => file) });
    return new Response(null, { status });
  };
  try {
    await work(got);
  } finally {
    globalThis.fetch = real;
  }
}

const message = { kind: "bug", text: "Ekranlar sayfası açılmıyor.", contact: "ada_1", computer: "Lumenox 2.16.0\nEkran kartı: RTX 5060", crashes: "Çökme raporu" };

test("a message arrives on Discord as a tidy card", () => withDiscord([], async (got) => {
  const DB = database();
  assert.equal(await write({ DB, DISCORD: "https://discord.test/hook" }, message), 204);
  const [{ address, card: { embeds: [embed], allowed_mentions: mentions }, files }] = got;
  assert.equal(address, "https://discord.test/hook");
  assert.equal(embed.title, "🐞 Hata bildirimi");
  assert.equal(embed.description, "Ekranlar sayfası açılmıyor.");
  assert.deepEqual(embed.fields.map((field) => field.value), ["ada\\_1", "Lumenox 2.16.0\nEkran kartı: RTX 5060"]);
  assert.equal(embed.footer.text, "Mesaj 1");
  assert.deepEqual(mentions, { parse: [] });
  assert.equal(files[0].name, "cokme-raporu.txt");
  assert.equal(await files[0].text(), "Çökme raporu");
  // Nothing in the database says where it came from.
  for (const table of ["messages", "senders", "salts"]) assert.ok(!JSON.stringify(DB.db.prepare(`SELECT * FROM ${table}`).all()).includes("203.0.113.7"));
}));

test("nobody can format, mention or hide a link", () => {
  const body = card({ id: 1, time: "2027-01-02T00:00:00.000Z", kind: "idea", contact: "", computer: "", crashes: "", text: "@everyone [hier](https://x.test) <@1> **a**" });
  assert.equal(JSON.parse(body.get("payload_json")).embeds[0].description, "\\@everyone \\[hier\\]\\(https://x.test\\) \\<\\@1\\> \\*\\*a\\*\\*");
  const long = card({ id: 1, time: "2027-01-02T00:00:00.000Z", kind: "idea", contact: "", computer: "", crashes: "", text: "*".repeat(4000) });
  assert.ok(JSON.parse(long.get("payload_json")).embeds[0].description.length <= 4096);
  assert.equal(long.get("files[0]").name, "mesaj.txt");
});

test("a message that Discord refuses waits for the next one", () => withDiscord([500, 429, 500], async (got) => {
  const env = { DB: database(), DISCORD: "https://discord.test/hook" };
  assert.equal(await write(env, message), 204);
  assert.equal(got.length, 0);
  assert.equal(await write(env, { kind: "idea", text: "Saat ekle" }), 204);
  assert.deepEqual(got.map((one) => one.card.embeds[0].footer.text), ["Mesaj 1", "Mesaj 2"]);
  // Without the secret nothing is lost either.
  const silent = { DB: database() };
  assert.equal(await write(silent, message), 204);
  assert.equal(silent.DB.db.prepare("SELECT sent FROM messages").get().sent, 0);
}));

test("floods stop, per connection and for everybody", () => withDiscord([], async (got) => {
  const env = { DB: database(), DISCORD: "https://discord.test/hook" };
  const say = (text, address) => write(env, { kind: "opinion", text }, { address });
  for (let i = 0; i < 5; i++) assert.equal(await say(`Mesaj ${i}`), 204);
  // The same text again was only sent twice by mistake.
  assert.equal(await say("Mesaj 1"), 204);
  assert.equal(await say("Bir daha"), 429);
  assert.equal(got.length, 5);
  for (let i = 0; i < 5; i++) assert.equal(await say(`Altı ${i}`, `2a02:e0:1:2::${i}`), 204);
  assert.equal(await say("Altı 6", "2a02:e0:1:2:9:9:9:9"), 429);
  for (let i = 0; i < 90; i++) assert.equal(await say(`Kalabalık ${i}`, `198.51.100.${i}`), 204);
  assert.equal(await say("Fazla", "192.0.2.1"), 429);
  assert.equal(got.length, 100);
}));

test("only the expected message is taken, and old ones go", () => withDiscord([], async () => {
  const DB = database();
  DB.db.exec("INSERT INTO messages (time, kind, text, contact, computer, crashes) VALUES ('2026-01-01T00:00:00.000Z', 'bug', 'eski', '', '', '')");
  DB.db.exec("INSERT INTO senders VALUES ('2026-01-01', 'x', 1); INSERT INTO salts VALUES ('2026-01-01', 'x')");
  const bad = ["", "[]", "null", "{}", "x".repeat(200_001), ...[{ kind: "spam" }, { kind: "constructor" }, { text: "" }, { text: " \u200b " }, { text: 1 }, { text: "x".repeat(4001) }, { extra: "x" }, { contact: "x".repeat(101) }]
    .map((change) => JSON.stringify({ ...message, ...change }))];
  for (const body of bad) assert.equal(await write({ DB }, body), 400, body.slice(0, 60));
  assert.equal(await write({ DB }, message, { type: "text/plain" }), 415);
  assert.equal(DB.db.prepare("SELECT COUNT(*) AS n FROM messages").get().n, 1);
  assert.equal(await write({ DB }, message), 204);
  assert.deepEqual(DB.db.prepare("SELECT text FROM messages").all().map((row) => row.text), [message.text]);
  assert.equal(DB.db.prepare("SELECT COUNT(*) AS n FROM senders").get().n + DB.db.prepare("SELECT COUNT(*) AS n FROM salts").get().n, 2);
  assert.equal(readMessage({ kind: "bug", text: "a\u202eb\r\nc" }).text, "ab\nc");
}));
