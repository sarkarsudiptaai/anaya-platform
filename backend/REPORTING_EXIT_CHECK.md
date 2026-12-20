# Reporting (5016) — Exit Check

Run this on your machine, from a fresh extraction of `anaya-service-template.zip`.
It proves Reporting end to end: the D8 catalog seeded, a POS sale
flowing through the consumer into KPI values, a report recomputed into a
snapshot, and a dashboard with a dashlet.

Reporting is **MongoDB, not PostgreSQL** — there is no SQL file for this
service (framework CONVENTIONS.md: "Reporting & BI — MongoDB collections,
no SQL"). It stores computed aggregates fed by consumers on the other
services' events, and serves them through its API. It never reads live
from the other services' APIs at query time — a dashboard renders when a
source service is down.

## 0. Prerequisites

- MongoDB running. Start it with the service:
  - `docker compose up -d mongodb reporting-api` (port 5016; Mongo on
    27017 localhost-only; database `anaya_reporting`)
  - or run Mongo yourself and start the Api from the project folder:
    `dotnet run --project src/Services/Reporting/Anaya.Reporting.Api -c Release`
    (run it from the Api project folder so appsettings resolve; port 5016;
    `ConnectionStrings__Reporting` points at your mongod)
- RabbitMQ running (the consumers need it — the POS sale in §3 only
  reaches Reporting through the broker).
- Identity (5001) running with Keycloak, and a platform JWT with
  `reporting.read` / `reporting.write` — same token flow as
  `IDENTITY_EXIT_CHECK.md`. The OWNER role carries both.
- POS (5008) running, for the sale in §3 (its own exit check covers its
  setup).

## 1. Smoke

- `GET /health` → 200. `GET /health/ready` → 503 without Mongo, 200 with one.
- `GET /swagger/v1/swagger.json` → 200. Swagger lists **15 `/api` paths,
  19 operations** across 6 controllers.
- Anonymous `GET /api/kpi-definitions`, `/api/dashboards` → 401 (the
  fallback authenticated-user policy). A token with only `reporting.read`
  calling `POST /api/dashboards` → 403.

## 2. Tests

```bash
cd tests/Anaya.Reporting.Tests
dotnet test
```

Expect: **137 tests total — 124 unit pass, 13 DB-gated**
(env `REPORTING_TEST_CONNECTION`, a Mongo connection string; they skip,
not fail, without it). The DB tests prove the seed (52 KPI + 24 report
definitions), the full sale → aggregate → recompute flow (snapshot
CURRENT → STALE → CURRENT), the unique indexes enforced by Mongo, the
tenant filter, the inbox exactly-once write, and the dashboard/dashlet
round-trip in position order against real Mongo. The Api tests prove the
HTTP flows below against a WebApplicationFactory with auth enforced.

## 3. One analytics cycle end to end

Get a token first (see §0), then Swagger: http://localhost:5016/swagger.

1. Seed: `GET /api/kpi-definitions?page=1&pageSize=100` → `total` **52**.
   `GET /api/report-definitions?page=1&pageSize=100` → `total` **24**.
   The seed runs on first read, once per tenant, never overwrites. Every
   definition is D8's: Owner, Priority, Purpose and the Definition text
   are the workbook's columns, seeded verbatim (verified in this build —
   see §5).
2. Make a sale in POS: follow `POS_EXIT_CHECK.md` §3 (open a day session,
   create a sale, add a line, pay, complete). Use a ₹330 sale so the
   numbers below match the test's worked example, or any total — then
   read that total back instead of 330. Wait a few seconds for the POS
   outbox relay (5s poll) and the Reporting consumer to run.
3. Read the value: `GET /api/kpi-values/K01/2026-12-04?storeId=<store-id>`
   → 200, `value` **330** (or your sale total),
   `components.netSales` **330**. The period key is the day (`YYYY-MM-DD`,
   per D8's Store × Day granularity for K01). Before any sale, the same
   call → **404** (no row yet — values are written by consumers, never
   typed in through the API).
4. Recompute the report: `POST /api/report-snapshots/recompute`
   `{"reportId":"R01","period":"2026-12-04","dimensions":{"storeId":"<store-id>","categoryId":null,"skuId":null,"cashierId":null,"supplierId":null,"channel":null}}`
   → 201, `status` CURRENT, `values.K01` **330**. Copy `id` as
   `<snapshot-id>`. `GET /api/report-snapshots/<snapshot-id>` → 200;
   `GET /api/report-snapshots?reportId=R01&period=2026-12-04` → `total` 1.
   (A later sale marks this snapshot STALE until recomputed — the
   consumer marks affected CURRENT snapshots STALE on every write.)
5. Dashboard: `POST /api/dashboards`
   `{"name":"Daily sales","ownerType":"ROLE","ownerId":"CASHIER","isDefault":true}`
   → 201; copy `id` as `<dashboard-id>`.
6. Dashlet: `POST /api/dashboards/<dashboard-id>/dashlets`
   `{"title":"Net sales today","chartType":"KPI_CARD","kpiIds":["K01"],"reportId":null,"dimensions":{"storeId":"<store-id>","categoryId":null,"skuId":null,"cashierId":null,"supplierId":null,"channel":null},"filters":null,"position":{"x":0,"y":0,"w":2,"h":1}}`
   → 201, `title` "Net sales today", `chartType` KPI_CARD. A dashlet
   carries KPIs *or* one report — never both/neither (both → **400**).
   There is no get-dashlet-by-id route; the create returns 201 with a
   `Location` header pointing at the dashboard's with-dashlets read.
7. One call for the UX: `GET /api/dashboards/<dashboard-id>/with-dashlets`
   → 200, `name` "Daily sales", `dashlets` length 1, in position order
   (Y, then X). This is the single fetch the analytics UX uses.

## 4. Verify in the database (the proof)

```javascript
// mongosh anaya_reporting
db.kpi_definitions.countDocuments()          // 52
db.report_definitions.countDocuments()       // 24
db.kpi_values.findOne({ kpiId: "K01" })      // value 330, components.netSales 330
db.report_snapshots.findOne({ reportId: "R01" }) // status CURRENT, values.K01 330
db.dashboards.countDocuments()               // 1
db.dashlets.countDocuments()                 // 1
db.outbox_events.find({}, { eventType: 1, aggregateId: 1, status: 1 })
// DashboardCreated, DashletAdded, ReportSnapshotComputed
db.inbox_events.countDocuments()             // ≥1 — the PosSaleCompleted row, PROCESSED
```

Expect: 52 + 24 definitions; one K01 value (330); one CURRENT R01
snapshot (K01 330); one dashboard, one dashlet; outbox shows
`DashboardCreated`, `DashletAdded`, `ReportSnapshotComputed` (each with
the real aggregate id; `status = PUBLISHED` within ~5 seconds if
RabbitMQ is up, `PENDING` if no broker is running); inbox shows the
`PosSaleCompleted` row PROCESSED. The same caveat as the other services
applies: the Api test asserts `OnlyContain(PENDING)` — if RabbitMQ *is*
running on your machine the relay flips rows to PUBLISHED on its
5-second pass, so that assertion can fail there while the service is
behaving correctly.

## 5. Notes and limits

- **No new KPI formula invented.** D8's formulas are the definitions;
  computation follows them. The seed is D8 verbatim — including Owner,
  Priority, Purpose and Definition text. (Verification fix, 2026-12-04:
  the first seed left Owner/Priority/Purpose null because the working
  extract did not carry those columns — but the D8 workbook does, so the
  seed was regenerated from the workbook with all columns and the
  seeder now passes them. All 5 projects rebuilt 0/0 afterwards.)
- **Values are written by consumers, never typed in.** There is no HTTP
  endpoint that writes a KPI value — the Api test's sale goes through the
  real `PosSaleCompleted` consumer, and so does yours (§3 step 2).
- **Known gaps, stated not hidden:** K27 (discount %), K36 (payment mix)
  and K42 (identified sales %) are NOT fed — the sale event carries no
  discount amounts, no tender breakdown and no customer id. K11/K13/K15
  record the received qty but their values stay null — the
  `InventoryStockReceived` event carries no unit cost, no on-hand total
  and no available total (a stock-balance snapshot event would feed
  them). K22/K23/K24/K26 are cut by period (and SKU for K22), not by
  supplier — the Procurement events carry no supplier id. K13's
  days-of-cover stays null in practice: the average-daily-sold input is
  read from this service's own K09 rows, which are per-store, not
  per-SKU. **K47 collision:** the sale consumer writes K47 `actualQty`
  (ADDITIVE) and the evaluation consumer writes `wape`/`bias` (RECORDED,
  replace) — on the same (K47, period, SKU/store) key the evaluation's
  replace wipes `actualQty`; the value is still WAPE. Out of scope by
  design (§3 of the design spec): K03, K10, K12/K52, K25, K28/K29/K46,
  K30/K37/K51, K50, plus K14, K16, K19, K21, K34, K35, K41, K45, K48 —
  each recorded in `KpiCoverage` with its missing input.
- **Voids reverse into the void's period**, not the sale's — the void
  event carries no sale date, and none is invented.
- **No idempotency keys in this service** — the Mongo design carries
  none, so there is no replay path; duplicates are 409s. Consumer
  redelivery is a no-op via the Mongo inbox (event id unique).
- **No multi-document transactions:** a standalone mongod has none, so
  `SaveChangesAsync` is a deliberate no-op; each repository call is its
  own write, and the consumer's inbox row is written first so a failed
  value write retries cleanly by redelivery.
- **Tests:** 137 total (124 unit + 13 DB-gated, env
  `REPORTING_TEST_CONNECTION`). `dotnet test` cannot run in this VM (the
  sandbox redirects .NET localhost TCP, so vstest's testhost never
  connects) — run it on your machine. The 13 DB-gated tests skip, not
  fail, without the connection string.
- **Not verified here:** DB-backed behaviour, authenticated calls,
  outbox publish, and the consumer end-to-end — no Mongo/RabbitMQ/
  Keycloak in this VM. This check is the place they are proven.
- **Docker:** `mongodb` (official `mongo:8`, volume `mongodbdata`, port
  27017 localhost-only) + `reporting-api` (port 5016, database
  `anaya_reporting`) are in `docker-compose.yml` — verified by YAML parse
  AND by membership under `services:` (21 services total; the
  GST/Planning/Exceptions compose lesson applied). **MongoDB.Driver
  3.14.1** was not in the local NuGet cache here — it restored from
  nuget.org; it will restore the same way on your machine.
- **Design spec correction:** the spec's §3 shorthand (`GoodsReceived`,
  `InvoiceMatched`, `InvoiceMismatch`) is corrected to the real contract
  record names (`ProcurementGoodsReceived`, `ProcurementInvoiceMatched`,
  `ProcurementInvoiceMismatch`) — queues and routing keys use the real
  names.
- **Dashlet UX:** the customisable analytics dashboards (add/remove/move/
  resize dashlets, charts) are the separate artifact after this backend
  — they read `GET /api/dashboards/{id}/with-dashlets` and the KPI/report
  endpoints above.

## Slice 11 addendum — tenant KPI definitions (2026-12-20)

Mongo only (`tenant_kpi_definitions`), no SQL. Verify: create KPI with
formula over stored components, compute for a period, export-now CSV;
missing component and division by zero fail with the component named;
invalid formula refused at create. Partial: scheduled export execution
and attribute-dimension aggregation deferred.

## Slice 13 addendum — KPI completion (2026-12-20, NOT live-proven)
Re-seed permissions (95) + re-login; Mongo gains `report_schedules`.
Verify: `GET /api/engines/coverage` lists all 52 KPIs with unfed named
+ reasons; `POST /api/engines/kpi/compute` K12 with cogs +
avgInventoryValue computes turnover, without avgInventoryValue returns
null + missing component named; K03/K10 compute where store open dates/
selling area are maintained; `POST /api/engines/recompute?period=`
re-derives stored values with completeness; `GET /api/engines/freshness`
flags stale snapshots; `POST /api/engines/rebuild-check` dedupes replay
event ids; schedules create + run-due records PENDING_INTENT only
(nothing sent until Slice 14 Integration).
