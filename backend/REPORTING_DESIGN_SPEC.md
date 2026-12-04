# Reporting (5016) — Design Spec

Authoritative definition source: **D8 Reporting & KPI Catalog**
(`~/workspace/your_files/retail-reporting-kpi-catalog/retail-reporting-kpi-catalog.xlsx`,
52 KPIs K01–K52, 24 reports R01–R24; plain-text extract at
`REPORTING_D8_EXTRACT.md` in this folder). A report never calculates a
number its own way — if a report total and a KPI disagree, the KPI
definition wins. **No new KPI formula is invented here.** Every formula,
source, granularity, refresh and owner below comes from D8.

Babi's direction (2026-12-04): strengthen Reporting into complete
analytics — dashlet-based, strong customisable UX, charts/graphs. This
spec covers the backend service (5016). The dashlet UX is a separate
artifact built after the backend lands, from the same D8 catalog and the
same API shapes.

## 1. Shape: stored snapshots, not live reads

Reporting (5016) is **MongoDB, no SQL** (framework CONVENTIONS.md).
Database `anaya_reporting`. It stores computed aggregates fed by
consumers on the other services' events, and serves them through its
API. It does NOT read live from the other services' APIs at query time
— a dashboard must render when a source service is down.

## 2. Collections

| Collection | Purpose | Key fields |
|---|---|---|
| `kpi_definitions` | The D8 catalog as data, seeded (52 docs). Read-only at runtime. | `kpiId` (K01–K52, unique per tenant), `domain`, `name`, `definition`, `formula` (D8 text), `granularity`, `refresh`, `owner`, `priority` |
| `report_definitions` | The D8 catalog as data, seeded (24 docs). Read-only at runtime. | `reportId` (R01–R24, unique per tenant), `name`, `purpose`, `kpiIds[]`, `granularity`, `refresh`, `owner` |
| `kpi_values` | Computed KPI values. One document per (kpiId, tenant, period, dimensions). | `kpiId`, `tenantId`, `period` (e.g. `2026-12`, `2026-12-04`, `2026-W49` — the D8 granularity decides the period key), `dimensions` ({storeId?, categoryId?, skuId?, cashierId?, supplierId?, channel?} — only the dimensions D8 names for that KPI), `components` (named numbers the D8 formula divides, e.g. `netSales`, `billCount` for K08), `value` (derived from components by the D8 formula where the components suffice, else null until they do), `lastEventId`, `updatedAt` |
| `report_snapshots` | A computed report instance. | `reportId`, `tenantId`, `period`, `dimensions`, `values` ({kpiId: value}), `computedAt`, `status` (CURRENT/STALE) |
| `dashboards` | A user's/role's dashboard definition. | `name`, `tenantId`, `ownerType` (ROLE/USER), `ownerId` (role name or user id), `isDefault`, `createdBy` (JWT sub) |
| `dashlets` | One tile on a dashboard. | `dashboardId`, `tenantId`, `title`, `chartType` (KPI_CARD / LINE / BAR / PIE / TABLE / GAUGE), `kpiIds[]` or `reportId`, `dimensions`, `filters` (raw JSON the caller owns; Domain never parses it), `position` {x, y, w, h}, `createdBy` |
| `outbox_events` | Mongo equivalent of the Postgres outbox. Same shape as the kernel OutboxEvent (eventType, aggregateId, tenantId, payload, status PENDING/PUBLISHED, occurredAt, publishedAt). | |
| `inbox_events` | Mongo equivalent of the Postgres inbox. Same shape (eventId unique, status RECEIVED/PROCESSED/FAILED). Exactly-once per consumer. | |

**Update modes for `kpi_values`** (per KPI, stated in code comments):
- **ADDITIVE** — the consumer adds deltas to components (sales totals,
  bill counts, units, points). Value is derived from components by the
  D8 formula at write time.
- **SNAPSHOT** — the consumer replaces the value with the latest
  observed state (stock on hand, available qty, open-case value). The
  event carries the state; nothing is summed.
- **RECORDED** — the consumer stores what the event carries and the
  value stays null until the missing input arrives (e.g. K06 margin
  needs COGS from the valuation; K07/K39 need GL costs). Never compute
  a value from an invented input.

**Deletes:** definitions are never deleted (seeded catalog). `kpi_values`
and `report_snapshots` are never deleted by the API (they are history;
a recompute overwrites). Dashboards/dashlets delete freely (owner only
— a user deletes their own, a role dashboard deletes by a user with
`reporting.write`).

## 3. Consumers (first build — the daily operational core)

Each consumer: queue `reporting.<EventName>`, routing key = event name,
tenant from the event, idempotent via `inbox_events` (event id = source
document id, redelivery is a no-op). No cross-service reads — a consumer
uses only the event payload. Where the payload lacks an input the D8
formula needs, record what it carries (RECORDED mode) and say so in the
report; never invent the missing input.

| Event (source service) | KPI values updated |
|---|---|
| `PosSaleCompleted` (POS) | K01, K02, K04, K05, K08 (components netSales + billCount), K09 (units + bills), K27 (discount value), K36 (payment mix by tender), K42 (identified sales flag), K47 actuals input |
| `PosSaleVoided` (POS) | Reverses the same sale components (negative deltas, same keys) |
| `PosDaySessionClosed` (POS) | K38 (counted vs expected cash), K40 (closed-with-exceptions flag) |
| `InventoryStockReceived` (Inventory) | K11 (value by bucket — RECORDED, needs unit cost from the event), K13, K15 (SNAPSHOT available) |
| `InventoryStockAdjusted` (Inventory) | K17 (count variance input), K20 (shrinkage input) |
| `ReturnReceived`, `ReturnRefunded` (Returns) | K31 (return value + units), K32 (reason mix), K33 (refund pending ageing input) |
| `LoyaltyPointsEarned`, `LoyaltyPointsRedeemed`, `LoyaltyPointsAdjusted` (Customer) | K43 (enrolment/active), K44 (earn/redeem/expiry/liability components) |
| `ForecastEvaluated` (Planning) | K47 (WAPE/Bias recorded as stated) |
| `OrderConfirmed`, `OrderFulfilmentDispatched`, `OrderDelivered` (Orders) | K49 (OTIF + cancellation components) |
| `JournalEntryPosted` (Finance) | K06/K07/K39 money inputs (RECORDED — journal totals only; COGS/valuation is not computed here) |
| `GoodsReceived` — real record name `ProcurementGoodsReceived` (Procurement) | K18 (fill input), K22 (accepted vs ordered), K23 (lead-time input) |
| `InvoiceMatched`, `InvoiceMismatch` — real record names `ProcurementInvoiceMatched`, `ProcurementInvoiceMismatch` (Procurement) | K24 (price variance), K26 (match exception rate) |

(Queue and routing keys use the real contract record names —
`reporting.ProcurementGoodsReceived`, etc. — never the shorthand above.)

**Out of scope for this build (stated, not silently dropped):** K03
(LFL needs store open/close dates — master data, not events), K10 (needs
selling area from the store master), K12/K52 (need inventory valuation
snapshots — the valuation service input does not exist yet), K25 (needs
published weights), K28/K29/K46 (need campaign/promotion masters),
K30/K37/K51 (need the Exceptions service's cases — wire when the
detection rules exist), K50 (needs GST tax lines — wire when the GST
consumer rules exist). Each is recorded in the code as a named gap with
its D8 source, not as a missing feature discovered later.

## 4. Commands / queries (Application)

- **Definitions:** ListKpiDefinitions, GetKpiDefinition, ListReportDefinitions, GetReportDefinition (read-only; seeded from D8 at startup — the seed reads the two catalog sheets' content as compiled-in data, 52 + 24 rows; the seed runs once per tenant on first use, never overwrites).
- **Values:** GetKpiValue (kpiId + period + dimensions), ListKpiValues (by kpiId/period), RecomputeReport (reportId + period + dimensions → builds/refreshes a `report_snapshots` row from current `kpi_values`; status CURRENT; a snapshot whose inputs changed since is STALE until recomputed), GetReportSnapshot, ListReportSnapshots.
- **Dashboards:** Create/Update/Delete/List/Get Dashboard; Add/Update/Remove/Reorder Dashlet; GetDashboardWithDashlets (one call returns the dashboard and its dashlets in position order — the UX's single fetch).
- **Events published:** `ReportSnapshotComputed` (reportId, period, status), `DashboardCreated`, `DashletAdded` (dashboardId). No other service consumes these today; they exist for the UX refresh and the future Python analytics layer.

## 5. Infrastructure / Api (deviations from SERVICE_BLUEPRINT.md, stated)

- **MongoDB.Driver** replaces EF Core + Npgsql. No DbContext, no
  migrations, no `ConfigureAuditable`. Document classes live in Domain
  (plain C# classes, `Id = Guid.NewGuid()` first line of every
  parameterized private ctor, same as the blueprint). `IRepository<T>`
  is implemented over `IMongoCollection<T>` (same interface shape,
  same "repositories never SaveChanges" rule — there is no SaveChanges;
  each repository call is its own write, and multi-document consistency
  comes from the consumer's inbox row + the value upsert in one
  transaction where the driver supports it, else documented as
  best-effort with the inbox row written first).
- **Outbox/inbox are Mongo collections** (see §2). The relay worker
  publishes from the Mongo outbox to exchange `anaya.events`, 5s/50,
  same as every other service.
- **Tenant filter:** every query filters `tenantId` explicitly (there
  is no EF query filter in Mongo) — the repository base enforces it.
- **Api:** 6 controllers (KpiDefinitions, ReportDefinitions, KpiValues,
  ReportSnapshots, Dashboards, Dashlets), permission split
  `reporting.read` / `reporting.write`, port **5016**, JWT auth, same
  ApiControllerBase/Program shape as Planning. No idempotency keys in
  this service (the DDL equivalent — the Mongo design — carries none),
  so no IsReplay handling; duplicates are 409s.
- **docker-compose:** add a `mongodb` service (official image, volume
  `mongodbdata`, port 27017 localhost-only) and `reporting-api` on 5016
  (database `anaya_reporting`, `ConnectionStrings__Reporting`).
  Verify by YAML parse AND by checking the service sits under
  `services:` (the GST/Planning/Exceptions compose lesson).
- **Tests:** same pattern as Planning (xunit, FluentAssertions, no Moq,
  hand-written fakes). DB-gated tests use `REPORTING_TEST_CONNECTION`
  (Mongo connection string); they skip without it. `dotnet test` cannot
  run in this VM — compile-verified only, as always.

## 6. What is NOT built

- No forecasting model, no replenishment algorithm, no new KPI formula.
  D8's formulas are the definitions; computation follows them.
- No Python AI layer (anomaly detection, recommendation workflows, RAG,
  NLP chatbot) — Babi's decision (2026-12-04): planned later, Python.
  This service is the data the Python layer will read.
- No chart rendering in the API — the API serves data; the dashlet UX
  (charts, customisation) is the separate artifact after the backend.
- No live cross-service reads at query time (see §1).
