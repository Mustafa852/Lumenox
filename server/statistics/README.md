# Statistics server

Counts the weekly reports of people who switched on *Help to improve Lumenox*. It only raises counters per week; there is no row per person, and addresses are neither read nor stored. Values shared by fewer than five reports are left out of the public summary, and more than 2000 reports a day are refused.

Results, for everybody: <https://lumenox-statistics.pages.dev/v1/summary>

Test: `node --test` (Node 24 or newer). It runs the worker on a real SQLite database in memory.

## How it is set up

On Cloudflare's free plan:

1. A D1 database `lumenox-statistics`, kept in the European Union, with the tables of `schema.sql`.
2. A Pages project `lumenox-statistics`, made by direct upload of a zip with `worker.js` as `_worker.js` and an empty `index.html`.
3. In the settings of the project a D1 binding named `DB` to that database. It takes effect with the next upload.

Lumenox takes the address from `statistics` in `src/ControlCenter.App/UpdateRepository.json`. If it is empty, Lumenox offers no statistics at all.
