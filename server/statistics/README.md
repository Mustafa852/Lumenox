# Server of Lumenox

## Statistics

Counts the weekly reports of people who switched on *Help to improve Lumenox*. It only raises counters per week; there is no row per person, and addresses are neither read nor stored. Values shared by fewer than five reports are left out of the public summary, and more than 2000 reports a day are refused.

Results, for everybody: <https://lumenox-statistics.pages.dev/v1/summary>

## Messages

Takes what people send under *Tell us what you think* and hands it to a private Discord channel. What Discord does not take is tried again with the next request.

Against spam: where the channel is, only the secret `DISCORD` of the server knows; five messages a day from one connection and 100 altogether; the same text only once; browsers of other websites cannot send; mentions, formatting and hidden links do not work. Instead of an address only a fingerprint is kept, mixed with a random number that is made anew every day. Messages are deleted after 90 days.

## Test

`node --test` (Node 24 or newer). It runs the worker on a real SQLite database in memory.

## How it is set up

On Cloudflare's free plan:

1. A D1 database `lumenox-statistics`, kept in the European Union, with the tables of `schema.sql`.
2. A Pages project `lumenox-statistics`, made by direct upload of a zip with `worker.js` as `_worker.js` and an empty `index.html`.
3. In the settings of the project a secret named `DISCORD` with the address of the channel's webhook. It must never stand in this repository. If it gets known, delete the webhook in Discord and store a new one.
4. In the settings of the project a D1 binding named `DB` to that database. It takes effect with the next upload.

Lumenox takes the address from `statistics` in `src/ControlCenter.App/UpdateRepository.json`. If it is empty, Lumenox offers no statistics at all. `feedback` there is the address for messages; without it only GitHub and copying are offered.
