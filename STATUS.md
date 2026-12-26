# Anaya — where we are now (2026-12-04; backend integration update 2026-12-19)

One package with the three layers as they stand today. Open `STATUS.md`
(this file) first, then the layer you want.

## What's in this zip

- `db/` — the database schema: 16 PostgreSQL files + 1 auth delta
  (`01`–`16`, `01b`), 157 tables, 17 services, 16 databases.
  Conventions and run instructions are in `db/CONVENTIONS.md`,
  `db/README.md`, `db/RUN_AND_VERIFY.md`.
- `backend/` — the .NET service template: solution, Shared Kernel,
  Shared.Security, all services built so far, exit checks, the service
  blueprint, Keycloak setup, build notes. Ports 5000–5017.
- `frontend/` — two pure-HTML click-through journeys, no JavaScript, no
  CDN, no external references. Open `index.html` from the unzipped
  folder (single files opened from a viewer break the relative links):
  - `frontend/anaya-pure-html-journey/` — the developer journey: 207
    pages (entry + 182 screens + 12 flows), with technical detail.
  - `frontend/anaya-user-journey-clean/` — the clean user journey:
    62 pages, no development guidelines or technical information.
    **Rebuilt 2026-12-04 in the Somnetics ERP style** (dark theme, top
    bar with tenant / company / role switchers, grouped left nav, KPI
    cards, dashlets) — same content, same links, same plain words.
  - `frontend/anaya-web/` — **the real web app (NEW 2026-12-04)**:
    Next.js 16 + React 19 + TypeScript, port 3000. App shell in the
    Somnetics style, entry journey (landing → signup → login → setup),
    four role dashboards wired to the Gateway with a labelled demo
    fallback. `npm install && npm run build && npm run dev`. Run
    instructions + live proof steps: `frontend/anaya-web/FRONTEND_EXIT_CHECK.md`.
    (`node_modules/` and `.next/` are NOT in the zip — run `npm install`.)

## Database — state

All 17 SQL files parse clean (705 statements, 0 errors, 0 INSERTs).
Only Identity's `01` + `01b` have been run against a live Postgres and
proven green — the rest are designed and parsed, not yet run. That run
is yours: `db/RUN_AND_VERIFY.md` has the order. Open flags: `skus.base_uom_id`
is NOT NULL while the UoM values are unconfirmed (M01); the GL is structure
only (built-in GL vs external accounting deferred to Phase 5/6); the
customer master is structure only (Phase 5).

## Backend — state

Built and verified here (each service: builds 0 warnings 0 errors,
live Api smoke test green, exit check written). The exit checks queue
on your machine — run them in order, they prove each service end to end:

| Service | Port | Status |
|---|---|---|
| Identity (5001) | 5001 | **Green on your machine** — the reference implementation |
| Catalog (5002) | 5002 | Built + verified here, exit check written |
| Pricing (5003) | 5003 | Repaired + verified here, exit check written |
| Procurement (5004) | 5004 | Built + verified here, exit check written |
| Production (5005) | 5005 | Built + verified here, exit check written |
| Inventory (5006) | 5006 | Built + verified here, exit check written |
| Warehouse (5007) | 5007 | Built + verified here, exit check written |
| POS (5008) | 5008 | Built + verified here, exit check written |
| Orders (5009) | 5009 | Built + verified here, exit check written |
| Returns (5010) | 5010 | Built + verified here, exit check written |
| Customer (5011) | 5011 | Built + verified here, exit check written |
| Finance (5012) | 5012 | Built + verified here, exit check written |
| GST (5013) | 5013 | Built + verified here, exit check written |
| Planning (5014) | 5014 | Built + verified here, exit check written |
| Exceptions (5015) | 5015 | Built + verified here, exit check written |
| Reporting (5016) | 5016 | Built + verified here, exit check written (MongoDB) |
| Integration (5017) | 5017 | Built + verified here, exit check written |
| Gateway (5000) | 5000 | Built + verified here, routes doc written |

Finance note: the first Tests attempt ended after writing only the
scaffold, so it was re-run fresh against the finished surface and
delivered all 302 tests (288 unit + 14 DB-gated). The complete Finance
service, tests included, is in `backend/`.

Known gaps, all recorded in the exit checks and `backend/BUILD_NOTES.md`:
- **Inventory integration pass COMPLETE in code (2026-12-19):** legs
  L1–L13 built (Slice 1 L1–L5, Slice 2 L6–L13), plus POS's first consumer
  (ReturnReceived marks the sale RETURNED, per-line qty_returned) and
  on-demand stock↔ledger reconciliation (`GET /api/reconciliation/stock`).
  Full solution builds 0 warnings/0 errors here; live RabbitMQ/Postgres
  proof is still owed on your machine (INVENTORY_EXIT_CHECK §2f–§2i,
  POS_EXIT_CHECK §6, RETURNS §7, PROCUREMENT §2b, WAREHOUSE §3b) — drain
  pre-2026-12-19 outbox rows first and apply the exit-check ALTERs.
  Scheduled reconciliation + automatic Exceptions casing deferred to
  S-E12.6; DLQ/backoff to S-E12.1. Next slice: Slice 3 (POS integrity
  core + FE foundation) per the backlog plan.
- Pricing has no Api (HTTP) tests and no validator tests.
- `dotnet test` cannot run in this sandbox (vstest localhost TCP hangs);
  run the tests on your machine.
- External integrations are placeholders only — interfaces + config,
  no live vendor calls.

## Frontend — state

The two HTML journeys above are the file-based frontends. The clickable
web previews (Retail POS MVP v4, the 182-screen complete web UI, the
user entry journey, the module integration & sync map) live in Muse's
Library, not in this zip — open them from the app. The 182-screen
inventory, the M01 freeze draft, the 25-slide deck and the PlantUML
diagrams are separate deliverables, not in this zip.

**anaya-web (2026-12-04) — the real web app, foundation + the full POS day
loop + Catalog masters, built and verified here:** Next.js 16.5.0 + React 19
+ TypeScript, port 3000. `npm run build` 0 errors (27/27 pages),
`npm run lint` clean, `npm test` 144/144 pass (14 files), dev-server smoke
green (entry pages 200, `/app/*` 307 → `/login` without a token, all pages
200 with the demo badge while the backend is down). Real Keycloak sign-in
(realm `anaya`, client `anaya-web`, callback `/auth/callback`) and a typed
API client to the Gateway — live when the stack is up, labelled demo figures
when it is not. The day loop is complete: open day (inline in Sell), Sell
(all five methods, scan, print, capture, HSN tax, offline queue), Handle a
return (inspect, one outcome, live exchange pricing), Receive stock (GRN +
QC), Check stock (balances, ATP, ledger), Close the day (payment mix,
variance, checklist). Catalog masters: brands, categories, UoM, SKUs
(guarded deletes), tax slabs + HSN read-only. Till follow-ons closed:
payment reference, batch selection (survives the offline queue), ATP check
at completion. Frozen integration points are documented in
`frontend/anaya-web/INTEGRATION_POINTS.md`. Remaining known gaps are listed
in `FRONTEND_EXIT_CHECK.md` (no customer linking, return lookup capped at
1,000 bills, search capped at 20, demo carries 3 SKUs not 12, no 3-way
match, no batch creation, no reorder levels). Not yet proven live here (no
backend runs in this sandbox) — the live proof is `FRONTEND_EXIT_CHECK.md`
Steps 4–5, on your machine.

## Decisions still open (yours)

- ~~Inventory integration pass §4 store pick~~ — settled 2026-12-19 under
  your "keep implementing": fulfilling store required at order confirm
  (and receiving store required at return receipt); reversible.
- ~~Returns refund cap~~ — settled 2026-12-19: cap on the ReturnedValue
  snapshot stored on return lines at receipt; caller-declared value
  retired.
- M01 sign-off: UoM values for the 5 named SKUs, RQ-06 Variants
  disposition, 17.8 Subcontracting disposition.
- Ginesys fold-in: fold the verified Part 2 findings into R1/R6, fold
  only some sections, or hold.

## Slice 3 — POS integrity (built 2026-12-19, not checked in)

Actor/approver identity is now real: POS request bodies carry no actor
GUIDs, manager approval is the manager's own token
(`X-Approver-Authorization`), 15 granular `pos.*` permissions (catalog 53;
cashier sells/opens only), store-scoped sessions (`store_id` claims, fail
closed), server business date + DB-enforced one OPEN session per till,
supervised re-open, close guards with audited force-close override,
append-only POS audit log, optimistic concurrency (409), aggregate
payment/expected-cash sums. Frontend: claims-driven shell, role landing,
permission-gated nav, live/demo discrimination (demo only when
unreachable; 401 → login). CI started (`.github/workflows/ci.yml`).
Partial/deferred, stated plainly: S-E11.1 primitives/catalogue/E2E/
switch-store, S-E12.3 beyond the start, price/tax authority (Slice 6 per
plan). Existing DBs need the §8a migration in POS_EXIT_CHECK and users
must re-login. Verified here: solution Release 0/0, harness 241 pass /
12 pre-existing fail / 25 skip, frontend 150/150 + lint + build. Live
proof owed on your machine (POS_EXIT_CHECK §8b). Backend source of truth
is the service template; `backend/` here syncs at check-in.

## Slice 4 — master sync + device provisioning (built 2026-12-19, not checked in)

Slice 3 was checked in as commit
`2a64c445a7287e071242142d31cd914daa7a9983` (84 files; `ci.yml` excluded —
GitHub App lacks workflow permission, still unpushed, do not retry).
Slice 4 is built in the template, not pushed: enrolled devices
(till/handheld, one-time enrolment code → device credential, hashes
only, revoke takes effect at day-open/sale/heartbeat/sync), versioned
master pack (projection + append-only change feed + snapshot/delta/ack
+ stale flag), store assortment with block/recall forced updates and
sale-line sellability, store price-list assignment + device override,
Catalog/Pricing propagation consumers into the pack (deactivation
cascade), fleet health API + `/app/devices` screen, barcode/PLU exact
lookup with embedded weight/price parsing. Permissions catalog 55
(`pos.device.read/manage` — existing tenants need seeding + re-login).
DDL: appended blocks in `08_pos.sql` (6 tables) + `02_catalog.sql`
(PLU + indexes), both SQL copies updated. Partial, stated plainly:
customer/stock pack producers, search/reporting propagation, ageing
alarms, till scan wiring to the lookup endpoint. Verified here:
solution Release 0/0, harness 9/9 new facts, frontend 156/156 + lint +
build. Live proof owed on your machine (POS_EXIT_CHECK §9,
CATALOG_EXIT_CHECK Slice 4). Next: Slice 5 offline-first POS + handheld
after check-in approval.

## Slice 5 — offline-first PWA + ingestion (built 2026-12-19, checked in `650fd374`)

Slice 4 checked in as commit `3d2521c9` (verified complete). Slice 5
built in the template + frontend, not pushed: PWA shell (manifest,
service worker, /offline), IndexedDB durable queue replacing the
localStorage silent-loss queue (write-confirmed, quota alarms, legacy
migration), master pack stored on device and used for offline selling
(price + HSN tax + assortment tombstones), offline documents bound to
enrolled device identity with per-device sequence, server ingestion
protocol (atomic per document, ack/reject reasons, duplicate detection
by payload hash), typed conflicts with executed resolution (charged
price stands, late sale never rewrites closed Z, repost/reverse),
Exceptions case per conflict, bounded offline authority with manager
override, capped offline returns + counts, global sync badge, fleet
ingestion truth, demo only on `ANAYA_DEMO=1` opt-in with watermark +
money-action acknowledgement, gateway 401 refresh-once. Permissions
catalog 56 (`pos.offline.override` — re-seed + re-login). DDL: Slice 5
block in `08_pos.sql`, both copies diff-identical. Partial, stated
plainly: non-sale downstream posting consumers (Returns/Inventory/
Warehouse) not built — documents ingest exactly once + event emitted;
reverse-sale approver UI follow-on (API complete); IndexedDB not
app-encrypted (recorded decision). Verified here: solution Release
0 warnings/0 errors; harness Slice5 10/10 + Exceptions 1/1 (Slice4
5/5, Slice3 9/9 still green); frontend tsc + vitest 155/155 + lint +
`next build` green. Pre-existing harness failures named in
BUILD_NOTES, untouched. Live proof owed on your machine
(POS_EXIT_CHECK §10). Slice 5 checked in as commit `650fd374`
(verified complete).

## Slice 6 — POS money authority + lifecycle/cash (built 2026-12-19, not checked in)

Slice 5 checked in as `650fd374`. Slice 6 built in the template +
frontend, not pushed: server price authority (store price list from
master pack, client price recorded not billed, manager override
audited), server tax authority (HSN GST fail-closed everywhere —
backend, FE tax lookup, pack, offline add; tax-inclusive back-calc,
CGST/SGST/IGST/cess split per line), discount cap + reason + bill
proration, pack-rule promotions, server invoice series per store+FY
with gap report/offline blocks, tender rules (cash-only change,
unique electronic reference, capture-before-complete, CREDIT customer
+ due date), line-void evidence + whole-void tender reversal +
post-close void block, cashier shift + blind handover, hold/recall,
drawer ledger in expected cash, blind denomination close with
variance governance, X/Z (sequential immutable snapshot, duplicate
reprint), receipt document + reprint control, no-sale/drawer-kick,
training mode excluded from money/stock, pack-multiplier base-qty
stock leg. Offline charged-price-stands intact. Permissions catalog
60 — re-seed + re-login. DDL Slice 6 block in `08_pos.sql`, both
copies diff-identical. Partial, stated plainly: promotion engine
(S-E9.7), voucher/credit ledgers (Customer/Finance), thermal receipt
rendering/peripherals, PIN quick-switch. Verified here: solution
Release 0/0; harness Slice6 9/9 (Slice3/4/5 still green; full POS
222 pass / 14 pre-existing fail named in BUILD_NOTES); frontend tsc +
vitest 156/156 + lint + `next build` green. Live proof owed on your
machine (POS_EXIT_CHECK §11). Next: Slice 7 handheld scanning after
check-in approval.

## Slice 7 — handheld scanning (built 2026-12-19, not checked in)

Slice 6 checked in as `fc9585c1`. Slice 7 built in the template +
frontend, nothing pushed: scanner abstraction (wedge/Bluetooth-HID one
pipeline, camera BarcodeDetector, GS1/embedded parsing — SPP stated
unavailable to web pages), barcode register with pack multiplier,
handheld tasks + label queue + pack price-check, atomic scan-to-
register deduction against ATP, offline COUNT/RECEIVE_DRAFT/
PICK_CONFIRM/SCAN_DEDUCT consumers (blind count, DRAFT GRN, pick
accumulation — human QC/post/sign-off preserved), scan pick +
dispatch manifest guard, `/app/handheld` hub with glove mode and
offline capture. Permissions 60 → 63 (re-seed + re-login); Slice 7
SQL blocks in 02/07/08, both copies, run once on existing DBs.
Verification: Anaya.sln Release 0/0, 18 new backend facts
harness-executed 18/18, frontend tsc/vitest 162/162/lint/build green.
Live proof (Postgres, RabbitMQ, gateway, enrolled handheld, camera/
wedge/printer hardware) still owed on Babi's machine. Next: Slice 8
inventory depth on scan truth.

## Slice 8 — inventory depth (built 2026-12-20, checked in as `0af31aa1`)

Slice 7 checked in as `ea70cc38`. Slice 8 built in template + frontend
and checked in as `0af31aa1`: allocation dispatch → in-transit → receipt confirmation
(no teleport, variance cased), batch balances + FEFO + recall quarantine
+ trace, replenishment parameters + signal engine → pending suggestion
with linkage (human approval), cycle-count recount/SoD, adjustment
SoD/high-tier, reservation partial release + TTL + expiry worker,
location balances + short-pick exceptions + work generation drafts,
allocation policy scarce split, WAC valuation + COGS snapshots (GRN unit
cost on event), `/app/stock/depth` screen. Permissions 63 → 66
(re-seed + re-login); Slice 8 SQL blocks in 06/07/14, both copies
diff-identical, run once on existing DBs. Partials stated in
BUILD_NOTES Slice 8. Verification: Anaya.sln Release 0/0, harness
15/15 new facts, regression 450 pass / 10 pre-existing stale fails,
frontend tsc/vitest 163/163/lint/next build green. Live proof owed on
Babi's machine. Next: Slice 9 billing + delivery + POD + settlement.

## Slice 9 — billing + delivery + POD + settlement (built 2026-12-20, not checked in)

Slice 8 checked in as `0af31aa1`. Slice 9 built locally, nothing pushed:
home-delivery address/slot/serviceability/source, delivery charge rules
derived into totals, order tax invoice (server serial per store+FY, GST
breakup fail-closed), pick/pack record with short-pick visibility,
dispatch challan/manifest (AWB/e-way placeholder), rider assignment +
out-for-delivery + POD (OTP hash-only/signature/photo, offline replay),
failed delivery + reattempt + RTO stock leg (Inventory IN + quarantine),
partial delivery with pro-rata refund, returns pickup / exchange visit,
partial allocation + backorder + substitution + cancel-after-pick,
tracking + notification placeholder log, COD collection + courier
settlement with maker-checker, channel-order ingestion staging,
`/app/orders` screen. Permissions 66 → 70 (re-seed + re-login); Slice 9
SQL block in 09_orders, all copies diff-identical, run once on existing
DBs. Partials in BUILD_NOTES Slice 9. Verification: Anaya.sln Release
0/0, harness 16/16 new facts, frontend tsc/vitest 165/165/lint/next
build green. Live proof owed on Babi's machine. Next: Slice 10 customer
/ loyalty identity (D-3 identity-key freeze is Babi's input at start).

## Slice 10 — customer / loyalty identity (built 2026-12-20, not checked in)

D-3 frozen by Babi 2026-12-20: phone-first customer identity
(normalised mobile is the key). Part A backend core: dedupe/merge/
consent/privacy, loyalty earn/clawback/expiry/liability, redeem,
campaigns/coupons, udhaar, idempotency. Part B: till linking
(lookup/quick-create/consent, attach pre/post-completion with
`pos.customer.attach`, walk-in), CREDIT/POINTS/COUPON tenders
fail-closed with completion settle against Customer, customer
device-pack producer (privacy-scoped snapshot/delta, merge/erase
tombstones, republish bootstrap), offline pack attach with typed
conflicts, returns refund to udhaar/points, `/app/customers` +
till picker screens. Permissions 70 → 81 (re-seed + re-login);
SQL blocks in 11_customer (Part A) and 08_pos/10_returns (Part B),
all copies, run once on existing DBs. Deferred: gift cards +
liability posting → Finance Slice 12; coupon stacking → Slice 11
S-E9.7. Verification: Anaya.sln Release 0/0, harness Part A
179/179 + Part B 27/27, frontend tsc clean / vitest 172/172 /
lint clean / next build green. Live proof owed on Babi's machine
(CUSTOMER_EXIT_CHECK §7–8, POS_EXIT_CHECK Part B addendum). Next:
Slice 11 pricing/promotions depth (incl. S-E9.7 coupon stacking).

## Slice 11 — domain-agnostic platform + tax/pricing engines (built 2026-12-20, not checked in)

Tenant config/feature flags/labels, numbering series with offline
blocks and gap audit, approval chains, versioned workflows, reference
codes, tenant calendar/fiscal periods, industry templates as data
(RETAIL default), data scopes (Identity); custom attributes, tenant
HSN overrides + tax-rate resolution, UoM policy/conversion, variant
matrix, media/kit/substitutes/SKU lifecycle (Catalog); one Shared
TaxEngine wired into POS + Orders + tax preview; pricing rules engine
with quote/explain and POS promotion/coupon stacking; stock policy
FEFO/FIFO/LIFO; tenant KPI formulas; `/app/admin` configuration UX.
Permissions 81 → 84 — re-seed + re-login. DDL blocks in
01/02/03/06 SQL, all 4 copies identical, run once. Full solution
Release 0/0, harness 33/33, frontend tsc/Vitest 176/176/ESLint/next
build green. Partials and live-proof list: BUILD_NOTES Slice 11 +
exit-check addenda. Next: Slice 12 Finance/GST — needs Babi's D-4
decision (built-in GL vs external accounting) before posting design
freezes; GST ledger/ITC/settlement/read-model work can proceed without
it. Not pushed — awaiting Babi's check-in approval.

## Slice 12 — Finance/GST simple traditional books (built 2026-12-20, not checked in)

D-4 FROZEN by Babi 2026-12-20: built-in GL in Anaya Finance is the
book of record — scoped simple/traditional in his words: "Rio, I want
to keep it simple finance module, traditional we are not building
accounting here." Plus: "We will keep integration point for accounting
data for importing and exporting" — vendor-neutral CSV/JSON export
(registers, receipts/payments, GST summary, receivables/payables,
expenses), validated idempotent import (opening balances, account
mappings, payment/receipt confirmations) with per-row import log, and
account-mapping config. Day book/cash book, sales/purchase registers,
AP/AR ageing, expenses, bank reconciliation, settlement queues, gift
cards, loyalty liability, COGS from snapshots; GST ledger auto-posting
from snapshots, HSN summary, registrations, GSTR-1/3B generation +
ARN, GSTR-2B ITC matching, e-invoice/e-way NOT_CONFIGURED placeholder
queues. Descoped: COA hierarchy, posting-rule engine, period/year-end
machinery, TDS/budget modules, consolidation. `/app/finance` +
`/app/gst` workbenches. Permissions 84 → 89 — re-seed + re-login. DDL
blocks in 04/10/12/13 SQL, all 4 copies md5-identical, run once. Full
solution Release 0/0, harness 44/44, frontend tsc/Vitest 180/180/
ESLint/next build green. Partials + live-proof list: BUILD_NOTES
Slice 12 + FINANCE/GST exit-check addenda. Next: Slice 13 Planning/
Exceptions/Reporting/Production — AI timing answered 2026-12-20
(deterministic only; future home-grown C# SLM agents, no Python),
RQ-06/RQ-08/17.8 if open.
Not pushed — awaiting Babi's check-in approval.

## Slice 13 — Planning / Exceptions / Reporting / Production (built 2026-12-20, checked in as `1939f8bf`)

Deterministic engines only. AI direction (Babi, 2026-12-20, verbatim):
"We will not use python rathen we will create small agents with AI
models using c#"; "We will create home grown frugal ai (SLMs)"; "We
will create chatbot and AI enabled searching on content and text";
corrected: "Sorry not search chatbot is user assistant while working we
will build in that way" — so no Python, home-grown frugal SLMs with C#
agents in a future phase: an in-module user-assistant chatbot while
working, plus AI-enabled search over content/text separately. Nothing
model-based built in Slice 13. Forecast rules + WAPE/Bias, OTB
WARN/BLOCK, replenishment to PENDING suggestion, detection rules →
cases with severity/SLA, maker-checker executions with rollback,
hash-chained audit, named KPIs compute from real components (unfed
named), MRP/routing/capacity/subcontracting legs (17.8 unconfirmed)/
cost variance. `/app/planning`, `/app/exceptions`, `/app/reporting`,
`/app/production` workbenches. Permissions 89 → 95 — re-seed +
re-login. DDL blocks in 01/05/14/15 SQL, all 4 copies md5-identical,
run once; Reporting adds Mongo `report_schedules`. Full solution
Release 0/0, harness 37/37, frontend tsc/Vitest 182/182/ESLint/next
build green. Partials + live-proof list: BUILD_NOTES Slice 13 +
exit-check addenda. Next: Slice 14 Integration dispatcher/adapters +
remaining frontend; e-commerce build-vs-buy is not a Slice 14 gate per
plan (still Babi's when reached). Not pushed — awaiting Babi's check-in
approval.

## Slice 14 — Integration dispatcher/adapters + remaining frontend (built 2026-12-20, checked in as `4589d259`)

Slice 13 checked in as `1939f8bf`. Babi 2026-12-20: "Ok complete till
14 make logical end." Slice 14 built and checked in as `4589d259` (107 files): signed
webhook dispatcher (HMAC-SHA256, retry/backoff, DEAD_LETTER DLQ,
append-only receipts, operator replay; transport config-gated, default
off — nothing sent), typed adapters for all 7 external points
(payment, marketplace/OMS, logistics, e-invoice/e-way, bank, SSO,
import/export) as NOT_CONFIGURED placeholders + fake contract tests —
no vendor named/frozen, no live vendor call. E-commerce build-vs-buy
NOT frozen: reversible default is channel adapter only, no storefront
built (flagged for Babi). Import/export pipeline (mapping, validation,
dry-run, partial-commit, staged rows + event, export hash/schedule),
event→webhook routing tenant-scoped with versioned envelopes,
`/app/integration` admin. Carry-overs closed: consumer DLQ on all 46
workers (retry queue + DLQ; delete old RabbitMQ queues once before
restart), offline RETURN consumer in Returns. Frontend waves:
onboarding checklist (any-code demo verify removed), global search +
registry nav, audit page, a11y/responsive/theme/print, i18n en+hi,
shell polish, lookup-cache perf. Permissions 95 → 97 — re-seed +
re-login. DDL Slice 14 block in 16_integration, all 4 copies
md5-identical, run once. Full solution Release 0/0, harness 41/41,
frontend tsc/Vitest 188/188/ESLint/next build green. Partials: 182 SCR
screens remain consolidated workbenches; import appliers downstream;
Slice 11 engine-enforcement wiring deferred (outside Slice 14 scope).
Live proof owed on Babi's machine. Program logical end: Slices 1–14
built and checked in; remaining = Babi decisions (e-commerce, vendor
freezes, M01, 17.8), live proof, future C# SLM agent phase — see
program close-out below.

## Program close-out — Slices 1–14 (logical end, Babi 2026-12-20)

Babi 2026-12-20: "Ok complete till 14 make logical end." The Anaya
strengthening program (gap analysis + 16-epic/188-story backlog,
2026-12-19) is closed at Slice 14. This is a logical end of the build
program, **not a claim of 100%**: what is built, what is partial or
deferred, and what is owed on Babi's side are named honestly below.
All slices are build/harness-verified in the build VM (full solution
Release 0 warnings/0 errors; Slice 14 reflection harness 41/41;
frontend tsc/Vitest 188/188/ESLint/next build green); none of Slices
1–14 has live proof yet — that runs on Babi's machine (see owed list).

### Slice state

| Slice | Scope | Commit |
|---|---|---|
| 1 | Inventory integration legs L1–L5 (stock moves on sale/return/transfer) | `a8b705d7` |
| 2 | Inventory legs L6–L13 + POS RETURNED + reconciliation | `a62cd08a` |
| 3 | POS integrity | `2a64c445` |
| 4 | Master sync server → stores → device + device provisioning | `3d2521c9` |
| 5 | Offline-first PWA till + ingestion | `650fd374` |
| 6 | POS money authority (server price/tax, discount caps, serials, split tender, shift, hold/recall, drawer, blind Z) | `fc9585c1` |
| 7 | Handheld scanning/registering with store deduction + device code layer | `ea70cc38` |
| 8 | Inventory depth (in-transit, batches/FEFO/recall, replenishment, cycle count, reservations, weighted-average valuation) | `0af31aa1` |
| 9 | Billing + home delivery/POD + COD/courier settlement | `848ddc98` |
| 10 | Customer phone-first identity, loyalty, coupons, udhaar | `c0daacac` |
| 11 | Domain-agnostic platform (settings/flags/terminology, numbering, approvals, workflows, fiscal calendar, industry templates, TaxEngine, pricing/promotion engine) | `dfe028b8` |
| 12 | Simple traditional Finance/GST + accounting import/export point; gift-card/loyalty subledgers | `b015213f` |
| 13 | Planning/Exceptions/Reporting/Production deterministic engines | `1939f8bf` |
| 14 | Integration dispatcher/adapters placeholders, consumer DLQ (46 workers), offline RETURN consumer, remaining frontend (onboarding/search/audit/a11y/i18n/shell/perf); permission catalog 97 | `4589d259` |

### Built vs partial/deferred (honest state)

Built: the full retail cycle in code — masters, catalog/pricing,
procurement, production, inventory (ATP, ledger, batches, valuation),
warehouse, POS online + offline with money authority, orders, returns,
customer/loyalty/udhaar, delivery/POD/settlement, simple Finance/GST,
planning/exceptions/reporting engines, domain-agnostic platform
engines, integration dispatcher + import/export pipeline — across 17
services + gateway, PostgreSQL per service, outbox/inbox events,
permission catalog at 97 codes.

Partial / deferred, explicitly not done:

- The 182-screen SCR catalogue is covered as consolidated module
  workbenches, not 182 individual screens.
- Slice 11 engine-enforcement wiring: several platform engines
  (approvals, workflows, numbering, fiscal calendar, data scopes,
  stock-policy gate, UoM/kit) exist but are not yet enforced by the
  aggregates that should consume them.
- Import commit stages rows + emits an event; owning-service appliers
  (Catalog/Customer/Inventory) are the follow-on.
- Global search is module registry + entity routing (phone/barcode/
  document); there is no cross-entity server search index.
- Hindi (i18n) covers shell/shop-floor strings, not every screen.
- All 7 external integration points (payment, marketplace/OMS,
  logistics, e-invoice/e-way, bank, SSO, import/export) are typed
  `NOT_CONFIGURED` placeholders with fake contract tests — no vendor
  named, frozen, or called live. Email/SMS sending is likewise a
  placeholder; report delivery can route via webhooks only.
- E-commerce build-vs-buy is **not frozen**: the reversible Slice 14
  default is channel adapter only (marketplace order ingestion exists
  from Slice 9); no storefront was built.
- Consumer DLQ replay is RabbitMQ republish (runbook in
  INTEGRATION_EXIT_CHECK); no in-app DLQ browser for consumer queues.
- Held deletion: dead code `LoyaltyHelpers.cs` remains on GitHub (the
  snapshot push route cannot delete; it still compiles).

### Owed on Babi's side

- CI: add `.github/workflows/ci.yml` himself or grant the GitHub App
  workflow permission (pushes of that file are rejected 403; CI does
  not run until then). Binary PWA icons (`icon-192.png`,
  `icon-512.png`) likewise still local-only — add them to GitHub.
- Live proof for Slices 1–14 on his machine: PostgreSQL DDL/EF,
  RabbitMQ event legs + DLQ/retry queues (delete old queues once
  before restart — inequivalent redeclare), Keycloak/claims, gateway
  routing, scanner/camera/printer hardware, offline till cold-start
  and ingestion, dispatcher HTTP to a real configured endpoint.
  Permission re-seed to catalog 97 + re-login required.
- Decisions still his: e-commerce build-vs-buy; vendor freezes for
  the 7 integration points; M01 masters sign-off (UoM per SKU,
  variants); 17.8 subcontracting confirmation.
- Future phase (not started): home-grown frugal SLM + C# agents —
  chatbot as user assistant while working (in-module, screen/task
  context, permission-scoped), AI search over content/text as a
  separate use case, human approval before any AI change to
  stock/price/payment/finance. No Python.

### Recommended next phase order

1. Live proof + CI (run Slices 1–14 on Babi's machine, fix what
   surfaces, get CI running).
   - Live proof achieved 2026-12-20 evening (native localhost: 17
     services + Gateway + Keycloak + frontend, OWNER dashboard).
     Findings fixed, check-in pending Babi approval: (a) Identity
     login roles/permissions empty (tenant-filtered repo under
     anonymous default tenant); (b) Gateway clusters point at Docker
     DNS names — durable fix written: Development config routes all 17
     clusters to localhost, compose env overrides back to DNS,
     LOCAL_RUN_GUIDE corrected;
     (c) frontend Blocking Route prerender error — session expiry
     clock read in AppShell via getSessionUser without await io()
     first (Cache Components + Partial Prefetching); fixed centrally
     in lib/auth.ts, tsc/vitest 188/eslint/next build green.
2. Pilot store hardening (one real store end-to-end: masters load,
   till day loop, offline behaviour, hardware).
3. Vendor freezes per integration point, one at a time as the pilot
   needs them (payment and logistics first, typically).
4. SLM agent phase (C# agents; user-assistant chatbot + AI search).
5. E-commerce build-vs-buy decision, then build/buy accordingly.

## Slice C — operations UI/backend (built 2026-12-26, not pushed)

Operations panels for procurement/inventory/warehouse/POS/orders/
customer/finance/GST/planning/reporting (permission-gated, live-first),
bin hierarchy + serial register backend, PRICE/SUPPLIER import
appliers, G1 gateway device routes, G7 server version floor,
storefront loyalty redeem UI + 429 UX. Detail + verification in
backend/BUILD_NOTES.md Slice C. SQL appends to run once:
06_inventory.sql (serial_units), 07_warehouse.sql (bin parent/kind).
Backend build/harness owed (no dotnet in build VM this session).
Not pushed — awaiting Slice B approval, parent batches the push.
