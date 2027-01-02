// Counts what people who switched statistics on tell Lumenox. There is no row per person: every answer only raises
// counters such as "week 2027-01, page, Game: 41". Addresses are neither read nor stored here.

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

export default {
  async fetch(request, env) {
    const path = new URL(request.url).pathname;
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
