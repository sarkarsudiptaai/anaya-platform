# Planning (5014) — Exit Check

Run this on your machine, from a fresh extraction of `anaya-service-template.zip`.
It proves Planning end to end: plans, forecasts, forecast evaluations,
replenishment suggestions, OTB budgets and assortments.

No forecasting model, no replenishment algorithm and no WAPE/Bias
computation exist in this service — the caller states the forecast
quantity and the suggestion quantity, and the caller computes WAPE/Bias
and this service records them. A suggestion never orders stock by itself:
approval only records a person's decision, and the follow-on purchase
order is created elsewhere (Procurement). Planning consumes nothing —
actual quantities arrive through this API via `record-actual`. The likely
consumer (`PosSaleCompleted` → record/accumulate actuals) needs the
actuals-aggregation rule (how sales are bucketed into per-SKU/store/
period actuals, how returns are treated), and the DDL carries no such
rule — none invented.

## 0. Prerequisites

- PostgreSQL running. Create the database and run the schema:
  - `createdb anaya_planning`
  - `psql -d anaya_planning -f sql/14_planning.sql` (8 tables, schema `planning`)
- `sql/14_planning.sql` is bundled in this zip (see `sql/README.md`).
- Identity (5001) running with Keycloak, and a platform JWT with
  `planning.read` / `planning.write` — same token flow as
  `IDENTITY_EXIT_CHECK.md`. The OWNER role carries both.
- Start Planning: `docker compose up -d planning-api` (port 5014), or run
  the Api from the project folder:
  `dotnet run --project src/Services/Planning/Anaya.Planning.Api -c Release`
  (run it from the Api project folder so appsettings resolve; port 5014).

## 1. Smoke

- `GET /health` → 200. `GET /health/ready` → 503 without a DB, 200 with one.
- `GET /swagger/v1/swagger.json` → 200. Swagger lists **20 `/api` paths,
  35 operations** across 6 controllers.
- Anonymous `GET /api/plans`, `/api/forecasts` → 401 (the
  fallback authenticated-user policy). A token with only `planning.read`
  calling `POST /api/plans` → 403.

## 2. Tests

```bash
cd tests/Anaya.Planning.Tests
dotnet test
```

Expect: **201 tests total — 187 unit pass, 14 DB-gated**
(env `PLANNING_TEST_CONNECTION`; they skip, not fail, without it).
The DB tests prove the full plan → approve → forecast → actual →
evaluate → suggestion → approve → mark-ordered flow, the unique
constraints (forecast, assortment) enforced by the DB, the tenant filter,
the one in-service FK (`forecast_evaluations.forecast_id → forecasts.id`,
Restrict), and the inbox exactly-once write against real Postgres. The
Api tests prove the HTTP flows below against a WebApplicationFactory
with auth enforced.

## 3. One planning cycle end to end

Get a token first (see §0), then Swagger: http://localhost:5014/swagger —
POST in this order, copying the `id` out of each response. Use one period
for the whole flow, e.g. `"2026-12"`, and one SKU + one store id
(any Guids — Catalog and the shops own those records; Planning does not
validate them across services).

1. Plan: `POST /api/plans`
   `{"planType":"SALES","period":"2026-12","storeId":"<store-id>"}` → 201,
   `status` DRAFT; copy `id` as `<plan-id>`.
2. Approve: `POST /api/plans/<plan-id>/approve` → 200, `status`
   APPROVED. An approved plan is never edited or deleted (update/delete
   → **400**).
3. Forecast: `POST /api/forecasts`
   `{"skuId":"<sku-id>","storeId":"<store-id>","period":"2026-12","forecastQty":120}`
   → 201; copy `id` as `<forecast-id>`. (A second forecast for the same
   SKU + store + period → **409**.)
4. Record the actual: `POST /api/forecasts/<forecast-id>/record-actual`
   `{"actualQty":96}` → 200, `actualQty` 96.
5. Evaluate it: `POST /api/forecast-evaluations`
   `{"forecastId":"<forecast-id>","wape":25,"bias":25}` → 201,
   `wape` 25, `bias` 25. The numbers come from the K47 definitions
   (D8): WAPE = |96 − 120| ÷ 96 × 100 = 25; Bias = (120 − 96) ÷ 96 × 100
   = 25 — computed by the caller, recorded here. WAPE is never negative;
   Bias is signed. An evaluation is a measured fact: it is never edited
   or deleted, and once a forecast has one, the forecast itself can no
   longer be updated, re-recorded or deleted (update → **400**, delete →
   **409**).
6. Suggestion: `POST /api/replenishment-suggestions`
   `{"skuId":"<sku-id>","storeId":"<store-id>","suggestedQty":50,"reason":"Low stock"}`
   → 201, `status` PENDING; copy `id` as `<suggestion-id>`.
7. Approve: `POST /api/replenishment-suggestions/<suggestion-id>/approve`
   → 200, `status` APPROVED, `approvedBy` = your token's `sub` (the
   approver is taken from the JWT, never from the body). Approval records
   the decision — it does not order stock.
8. Mark ordered: `POST /api/replenishment-suggestions/<suggestion-id>/mark-ordered`
   → 200, `status` ORDERED. This only records that the follow-on purchase
   order was created elsewhere.
9. OTB budget: `POST /api/otb-budgets`
   `{"period":"2026-12","categoryId":null,"budgetAmount":10000}` → 201;
   copy `id` as `<budget-id>`.
10. Record spending past the budget: `POST /api/otb-budgets/<budget-id>/record-spending`
    `{"amount":25000}` → 200, `spentAmount` 25000. A budget is a planning
    figure only — spending past it is recorded, not refused (no cap is
    enforced; the DDL carries none). `spentAmount` moves only through
    `record-spending`, never typed directly.
11. Assortment: `POST /api/assortments`
    `{"storeId":"<store-id>","skuId":"<sku-id>","effectiveFrom":"2026-12-01"}`
    → 201, `status` LISTED; copy `id` as `<assortment-id>`.
12. Delist: `POST /api/assortments/<assortment-id>/delist` → 200,
    DELISTED. Relist: `POST /api/assortments/<assortment-id>/relist` →
    200, LISTED. A LISTED assortment is delisted, never deleted outright
    (delete → **409** while LISTED).

## 4. Verify in the database (the proof)

```sql
-- the cycle's records
SELECT plan_type, period, status FROM planning.plans;
SELECT sku_id, period, forecast_qty, actual_qty FROM planning.forecasts;
SELECT wape, bias FROM planning.forecast_evaluations;
SELECT suggested_qty, status, approved_by FROM planning.replenishment_suggestions;
SELECT budget_amount, spent_amount FROM planning.otb_budgets;
SELECT status, effective_from FROM planning.assortments;
-- the outbox events were written in the same transactions, then published
SELECT event_type, aggregate_id, status, published_at FROM planning.outbox_events
 ORDER BY occurred_at DESC;
```

Expect: one APPROVED SALES plan for 2026-12; one forecast (120 forecast,
96 actual); one evaluation (WAPE 25, Bias 25); one ORDERED suggestion
(50, approved by your user id); one OTB budget (10000 budget, 25000
spent); one LISTED assortment. Outbox shows `PlanCreated`,
`PlanApproved`, `ForecastRecorded`, `ForecastEvaluated`,
`ReplenishmentSuggested`, `ReplenishmentApproved`,
`ReplenishmentOrdered`, `OtbBudgetSet`, `OtbSpendingRecorded`,
`AssortmentListed`, `AssortmentDelisted` — each with the real aggregate
id. `status = PUBLISHED` within ~5 seconds if RabbitMQ is up (the relay
polls every 5s); `PENDING` if no broker is running. The same caveat as
Finance/GST applies: the Api test asserts `OnlyContain(PENDING)` — if
RabbitMQ *is* running on your machine the relay flips rows to PUBLISHED
on its 5-second pass, so that assertion can fail there while the service
is behaving correctly. The `inbox_events` table exists but stays empty:
Planning publishes only and consumes nothing.

## 5. Notes and limits

- **No forecasting model, no replenishment algorithm, no WAPE/Bias
  computation invented.** The caller states the forecast and suggestion
  quantities; the caller computes WAPE/Bias and this service records
  them.
- **A suggestion never orders stock by itself** — Approve only records
  the decision; MarkOrdered only records that the follow-on PO was
  created elsewhere. This is the human-approval non-negotiable in code
  form.
- **OTB is a planning figure only** — no cap enforced (the DDL carries
  none); spending past the budget is recorded, not refused.
- **Deletes guarded** — Plan DRAFT-only, Forecast no-evaluation,
  Suggestion PENDING-only, OtbBudget zero-spent-only, Assortment
  DELISTED-only; all 409 otherwise. ForecastEvaluation has no
  update/delete at all.
- **No consumers, by design:** actual quantities arrive through this
  API via `record-actual`. The likely consumer (`PosSaleCompleted` →
  record/accumulate actuals) needs the actuals-aggregation rule the DDL
  does not carry. `IInboxStore` exists anyway for the first consumer.
- **No idempotency keys in this service** — the DDL has no
  `idempotency_key` column on any table, so there is no replay path;
  duplicates are 409s.
- **Tests:** 201 total (187 unit + 14 DB-gated, env
  `PLANNING_TEST_CONNECTION`). `dotnet test` cannot run in this VM (the
  sandbox redirects .NET localhost TCP, so vstest's testhost never
  connects) — run it on your machine. The 14 DB-gated tests skip, not
  fail, without the connection string.
- **Not verified here:** DB-backed behaviour, authenticated calls, and
  outbox publish — no Postgres/RabbitMQ/Keycloak in this VM. This check is
  the place they are proven.
- **Docker:** `planning-api` is in `docker-compose.yml` (port 5014,
  database `anaya_planning` on the shared `postgres` container).
- **Verification note:** the Tests agent's report said "35 routes" for
  the Api surface — that counts operations, not paths; verified on disk:
  **20 paths / 35 operations**.

## Slice 8 addendum — replenishment (2026-12-20, NOT live-proven)
Run Slice 8 block in `sql/14_planning.sql` once. Verify:
`POST /api/replenishment-suggestions/parameters` upserts SKU×store params
(ROP/min/max/safety/lead/presentation, PO or TRANSFER source);
`POST /api/replenishment-suggestions/evaluate-signal` with ATP/in-transit/
avg-daily-demand snapshot triggers before ATP=0, creates one PENDING
suggestion with linkage (supplier/from-store, ATP at signal), repeat
evaluation returns alreadyPending. Human approve retained; mark-ordered
accepts linkedDocumentId (draft PO/transfer creation downstream is not
built — see BUILD_NOTES Slice 8 partials).

## Slice 13 addendum — deterministic engines (2026-12-20, NOT live-proven)
Run Slice 13 block in `sql/14_planning.sql` once; re-seed permissions
(95) + re-login. Verify: `POST /api/engines/actuals` records POS actual
and a RETURNS actual nets negative, same `sourceDocumentKey` replay is a
duplicate no-op; `POST /api/engines/forecast/run` (planning.engine.run)
with MOVING_AVERAGE over recorded actuals returns steps + explain and
writes forecast rows, with no actuals it refuses (never invented);
`GET /api/engines/forecast/accuracy` returns WAPE/Bias; calendar
`POST /api/engines/calendar` accepts `2026-12` MONTH and rejects a
mismatched code; OTB commit in BLOCK mode over budget is refused, WARN
records flagged; `POST /api/engines/replenishment/compute` creates one
PENDING suggestion (repeat returns duplicatePending), approval flow
unchanged. No AI model is called anywhere.
