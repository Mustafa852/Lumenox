// The server of Lumenox. It does two things that have nothing to do with each other:
//
// /v1/report    Counts what people who switched statistics on tell. There is no row per person: every answer only raises
//               counters such as "week 2027-01, page, Game: 41". Addresses are neither read nor stored for this.
// /v1/feedback  Takes what somebody wrote under "Tell us what you think" and hands it to the developer on Discord. Where
//               that is (env.DISCORD) is a secret of the server and stands neither here nor in Lumenox.

// Only functions may be exported here: Cloudflare takes every export for something it can call.
const PAGES = ["Dashboard", "Computer", "Hardware", "Game", "Processes", "Startup", "Cleaner", "Network", "Repair", "History", "Monitors", "Tweaks", "Settings"];
const LARGEST = 2048;
/** Values that fewer people share are not shown, so that nobody can be picked out. */
const FEWEST = 5;
/** Reports taken per day. Far more than expected, and few enough that a flood cannot use up the account's free writes. */
const MOST = 2000;

const text = (pattern) => (value) => (typeof value === "string" && pattern.test(value) ? value : null);
const FIELDS = {
  version: text(/^\d{1,3}\.\d{1,3}\.\d{1,3}$/),
  windows: text(/^(10|11) \d{5}$/),
  language: text(/^(tr|en)$/),
  graphics: text(/^(NVIDIA|AMD|Radeon|Intel)[A-Za-z0-9 ()-]{0,60}$/),
  memory: text(/^(<8|8|16|24|32|48|64|>64) GB$/),
  device: text(/^(desktop|laptop)$/),
};

/** Messages taken per day, from everybody together and from one connection. */
const MOST_MESSAGES = 100;
const MOST_FROM_ONE = 5;
const LARGEST_MESSAGE = 200_000;
/** Days until a message is deleted here. */
const KEPT = 90;
const KINDS = {
  bug: { title: "🐞 Hata bildirimi", color: 0xff7a85 },
  idea: { title: "💡 Özellik isteği", color: 0xffd866 },
  opinion: { title: "💬 Görüş", color: 0x7ee2b0 },
};
/** The longest text of each part. The same numbers stand in Lumenox. */
const PARTS = { text: 4000, contact: 100, computer: 1000, crashes: 40_000 };

/** Only known fields with the expected form get through; anything else makes the whole report invalid. */
export function read(report) {
  if (report === null || typeof report !== "object" || Array.isArray(report)) return null;
  const counted = [];
  for (const [name, value] of Object.entries(report)) {
    if (name === "pages") {
      if (!Array.isArray(value) || value.length > PAGES.length || value.some((page) => !PAGES.includes(page))) return null;
      counted.push(...[...new Set(value)].map((page) => ["page", page]));
    } else if (Object.hasOwn(FIELDS, name) && FIELDS[name](value) !== null) {
      counted.push([name, value]);
    } else {
      return null;
    }
  }
  return report.version ? [["reports", "all"], ...counted] : null;
}

/** The Monday of the week, so that the time of a report says nothing about a person. */
export function week(now) {
  const day = new Date(Date.UTC(now.getUTCFullYear(), now.getUTCMonth(), now.getUTCDate()));
  day.setUTCDate(day.getUTCDate() - ((day.getUTCDay() + 6) % 7));
  return day.toISOString().slice(0, 10);
}

/** Invisible characters and those that turn the direction of writing around have no place in a message. */
const clean = (value) => value.replace(/\r\n?/g, "\n").replace(/[\u0000-\u0008\u000b-\u001f\u007f-\u009f\u200b-\u200f\u2028-\u202e\u2060-\u206f\ufeff]/g, "").trim();

/** A message with known parts of the expected length, or null. */
export function readMessage(message) {
  if (message === null || typeof message !== "object" || Array.isArray(message)) return null;
  const { kind, ...parts } = message;
  if (typeof kind !== "string" || !Object.hasOwn(KINDS, kind)) return null;
  const read = { kind, text: "", contact: "", computer: "", crashes: "" };
  for (const [name, value] of Object.entries(parts)) {
    if (!Object.hasOwn(PARTS, name) || typeof value !== "string" || value.length > PARTS[name]) return null;
    read[name] = clean(value);
  }
  return read.text ? read : null;
}

/** Discord shows the text as it was written: no formatting, no hidden links, no mentions. */
const plain = (value) => value.replace(/[\\*_~`|<>#[\]()@]/g, "\\$&");

/** How a message looks on Discord: one tidy card, and the crash report as a file. */
export function card(message) {
  const text = plain(message.text);
  const files = [];
  // Discord shows at most 4096 characters.
  if (text.length > 4000) files.push(["mesaj.txt", message.text]);
  if (message.crashes) files.push(["cokme-raporu.txt", message.crashes]);
  const fields = [];
  if (message.contact) fields.push({ name: "Cevap için", value: plain(message.contact) });
  if (message.computer) fields.push({ name: "Bilgisayar", value: plain(message.computer).slice(0, 1000) });
  const kind = KINDS[message.kind];
  const body = new FormData();
  body.set("payload_json", JSON.stringify({
    username: "Lumenox",
    allowed_mentions: { parse: [] },
    embeds: [{
      title: kind.title,
      color: kind.color,
      description: text.length > 4000 ? `${text.slice(0, 3900)}…\n\nTamamı ekteki dosyada.` : text,
      fields,
      footer: { text: `Mesaj ${message.id}` },
      timestamp: message.time,
    }],
  }));
  // The mark at the front lets every program show Turkish letters.
  files.forEach(([name, content], index) => body.set(`files[${index}]`, new Blob(["\ufeff", content], { type: "text/plain" }), name));
  return body;
}

/** Hands over what Discord does not have yet. Whatever fails stays here and is tried again with the next request. */
async function deliver(env, wait) {
  if (!env.DISCORD) return;
  const { results } = await env.DB.prepare("SELECT * FROM messages WHERE sent = 0 AND tries < 20 ORDER BY id LIMIT ?1").bind(5).all();
  for (const message of results) {
    // Two requests at the same time must not hand it over twice.
    const claimed = await env.DB.prepare("UPDATE messages SET sent = 1, tries = tries + 1 WHERE id = ?1 AND sent = 0 RETURNING id").bind(message.id).all();
    if (claimed.results.length === 0) continue;
    let arrived = false;
    for (let attempt = 0; attempt < 3 && !arrived; attempt++) {
      try {
        const answer = await fetch(env.DISCORD, { method: "POST", body: card(message) });
        arrived = answer.ok;
        if (!arrived && answer.status !== 429 && answer.status < 500) break;
      } catch {
        // Not reachable right now.
      }
      if (!arrived && attempt < 2) await wait(2000 * (attempt + 1));
    }
    if (!arrived) await env.DB.prepare("UPDATE messages SET sent = 0 WHERE id = ?1").bind(message.id).all();
  }
}

/**
 * Tells whether two messages of a day come from the same connection, without keeping the address: only a fingerprint
 * of it, mixed with a random number that is made anew every day and deleted together with the fingerprints.
 */
async function sender(address, today, env) {
  await env.DB.prepare("INSERT INTO salts (day, salt) VALUES (?1, ?2) ON CONFLICT (day) DO NOTHING").bind(today, crypto.randomUUID()).all();
  const { results } = await env.DB.prepare("SELECT salt FROM salts WHERE day = ?1").bind(today).all();
  // With IPv6 one connection owns all addresses that begin alike.
  const line = address.includes(":") ? [...address.split("::")[0].split(":"), "0", "0", "0", "0"].slice(0, 4).join(":") : address;
  const hash = await crypto.subtle.digest("SHA-256", new TextEncoder().encode(`${results[0].salt} ${line}`));
  return [...new Uint8Array(hash)].slice(0, 16).map((byte) => byte.toString(16).padStart(2, "0")).join("");
}

/** Takes a message. Refuses floods before anything is written. */
async function take(request, env) {
  // Other websites cannot send this type without asking first, and they get no answer to that.
  if (!/^application\/json\b/i.test(request.headers.get("Content-Type") ?? "")) return 415;
  const body = await request.text();
  let message = null;
  try {
    message = body.length <= LARGEST_MESSAGE ? readMessage(JSON.parse(body)) : null;
  } catch {
    // Not JSON: refused below.
  }
  if (!message) return 400;

  const now = new Date();
  const today = now.toISOString().slice(0, 10);
  const who = await sender(request.headers.get("CF-Connecting-IP") ?? "", today, env);
  const day = `${today}%`;
  const [all, own, same] = await Promise.all([
    env.DB.prepare("SELECT COUNT(*) AS count FROM messages WHERE time LIKE ?1").bind(day).all(),
    env.DB.prepare("SELECT count FROM senders WHERE day = ?1 AND sender = ?2").bind(today, who).all(),
    env.DB.prepare("SELECT id FROM messages WHERE time LIKE ?1 AND kind = ?2 AND text = ?3 LIMIT 1").bind(day, message.kind, message.text).all(),
  ]);
  // Sent again because the first answer got lost: it is here already.
  if (same.results.length > 0) return 204;
  if (all.results[0].count >= MOST_MESSAGES || (own.results[0]?.count ?? 0) >= MOST_FROM_ONE) return 429;
  const raised = await env.DB.prepare("INSERT INTO senders (day, sender, count) VALUES (?1, ?2, 1) ON CONFLICT (day, sender) DO UPDATE SET count = count + 1 RETURNING count").bind(today, who).all();
  if (raised.results[0].count > MOST_FROM_ONE) return 429;
  await env.DB.prepare("INSERT INTO messages (time, kind, text, contact, computer, crashes) VALUES (?1, ?2, ?3, ?4, ?5, ?6)")
    .bind(now.toISOString(), message.kind, message.text, message.contact, message.computer, message.crashes).all();
  return 204;
}

/** Old messages, and everything about senders of earlier days. */
async function tidy(env, now) {
  const today = now.toISOString().slice(0, 10);
  const oldest = new Date(now.getTime() - KEPT * 86_400_000).toISOString();
  await env.DB.batch([
    env.DB.prepare("DELETE FROM senders WHERE day < ?1").bind(today),
    env.DB.prepare("DELETE FROM salts WHERE day < ?1").bind(today),
    env.DB.prepare("DELETE FROM messages WHERE time < ?1").bind(oldest),
  ]);
}

/** What goes on after the answer, so that nobody has to wait for it. */
function afterwards(env, context) {
  context?.waitUntil(deliver(env, env.WAIT ?? ((time) => new Promise((done) => setTimeout(done, time)))));
  context?.waitUntil(tidy(env, new Date()));
}

export default {
  async fetch(request, env, context) {
    const path = new URL(request.url).pathname;
    if (request.method === "POST" && path === "/v1/feedback") {
      const status = await take(request, env);
      if (status === 204) afterwards(env, context);
      return new Response(null, { status });
    }

    if (request.method === "POST" && path === "/v1/report") {
      const body = await request.text();
      let counted = null;
      try {
        counted = body.length <= LARGEST ? read(JSON.parse(body)) : null;
      } catch {
        // Not JSON: refused below.
      }
      if (!counted) return new Response(null, { status: 400 });
      const today = new Date().toISOString().slice(0, 10);
      const taken = await env.DB.prepare("SELECT count FROM days WHERE day = ?1").bind(today).all();
      if ((taken.results[0]?.count ?? 0) >= MOST) return new Response(null, { status: 503 });
      const raise = env.DB.prepare("INSERT INTO counts (week, name, value, count) VALUES (?1, ?2, ?3, 1) ON CONFLICT (week, name, value) DO UPDATE SET count = count + 1");
      const monday = week(new Date());
      await env.DB.batch([
        env.DB.prepare("INSERT INTO days (day, count) VALUES (?1, 1) ON CONFLICT (day) DO UPDATE SET count = count + 1").bind(today),
        ...counted.map(([name, value]) => raise.bind(monday, name, value)),
      ]);
      afterwards(env, context);
      return new Response(null, { status: 204 });
    }

    // Public on purpose: everybody can see what is known.
    if (request.method === "GET" && path === "/v1/summary") {
      const { results } = await env.DB.prepare("SELECT week, name, value, count FROM counts WHERE count >= ?1 ORDER BY week DESC, name, count DESC LIMIT 2000").bind(FEWEST).all();
      return Response.json(results);
    }

    return new Response(null, { status: 404 });
  },
};
