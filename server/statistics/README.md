# Statistics server

Counts the weekly reports of people who switched on *Help to improve Lumenox*. It only raises counters per week; there is no row per person, and addresses are neither read nor stored. Values shared by fewer than five reports are left out of the public summary.

Test: `node --test` (Node 24 or newer). It runs the worker on a real SQLite database in memory.

## Setting it up

Needs a free Cloudflare account. In this folder:

1. `npx wrangler login`
2. `npx wrangler d1 create lumenox-statistics` and put the printed `database_id` into `wrangler.toml`
3. `npx wrangler d1 execute lumenox-statistics --remote --file schema.sql`
4. `npx wrangler deploy` prints the address
5. Put `<address>/v1/report` into `src/ControlCenter.App/UpdateRepository.json` as `statistics`

While that address is empty, Lumenox offers no statistics at all. The results are at `<address>/v1/summary`.
