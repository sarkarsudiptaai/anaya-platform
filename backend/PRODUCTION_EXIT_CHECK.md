# Production — Exit Check (prove the service end-to-end)

Written 2026-12-04 for Production (5005), built the same day to the
blueprint-v2 pattern: BOM → work order → material issue → QC → production
receipt → costing. Port 5005.

Babi runs this on his own machine — there is no PostgreSQL, RabbitMQ or Docker
in Rio's environment, so none of this was run live here. Verified here instead:
all 5 Production projects build 0 warnings 0 errors (the whole solution
builds too), and the Api smoke-tested live (/health 200, /health/ready 503
without a DB, Swagger 200, anonymous calls 401, 40 API paths).

## What "pass" means

1. `05_production.sql` applied: 14 tables in `anaya_production`, including
   `outbox_events` and `inbox_events`.
2. `dotnet test`: 191 unit tests pass, 6 database tests pass (not skipped).
3. API running: `GET /health` → 200, `GET /health/ready` → 200.
4. One work order taken end-to-end through the API — BOM v1 → WO → release →
   issue → QC PASS → receipt → complete → cost recorded — and the
   `ProductionReceiptPosted` outbox row `PUBLISHED` (RabbitMQ up) or `PENDING`
   with the relay retrying (RabbitMQ down; the API must not crash).
5. Consumer leg: **not provable yet** — `ProductionReceiptPosted` carries the
   finished-goods posting (one SKU: `FgSkuId`, `QtyReceived`, `BatchId?`) and
   `ProductionRawMaterialIssued` carries the stock-out signal, both so
   Inventory (5006) can post stock without a follow-up read. Inventory is not
   built yet. What this check proves is API → database → outbox → RabbitMQ
   exchange (`anaya.events`). Do not treat a PUBLISHED outbox row as proof a
   consumer got it.

## Auth — read this before the API steps

Production enforces auth on every API route except `/health` and
`/health/ready`. Unauthenticated calls return **401**; a token without the
needed permission returns **403**. You need a platform JWT from Identity
(green on your machine since 2026-12-04): log in through Keycloak as the
Identity admin user (see `KEYCLOAK_SETUP.md` Step 7), then
`POST http://localhost:5001/api/auth/login` with the authorization code or ID
token, and copy the `accessToken`. The admin user has the OWNER role, which
carries `production.read` and `production.write`. In Swagger
(http://localhost:5005/swagger) click **Authorize** and paste
`Bearer <accessToken>`. Identity and Production must validate tokens with the
**same signing key** — in local dev both use the same DEV ONLY placeholder from
their `appsettings.Development.json`, so this already works.

## Rules the flow depends on (read before running it)

- **Work-order lifecycle:** DRAFT → RELEASED → IN_PROGRESS → QC_PENDING →
  COMPLETED → CLOSED. CANCELLED only from DRAFT / RELEASED / IN_PROGRESS.
  `Start` is an explicit call, but the first raw-material issue also
  auto-starts a RELEASED order. `Complete` is the supervisor's explicit call —
  full production does **not** auto-complete; it also covers accepted short
  production. `Close` only from COMPLETED.
- **Finished goods enter stock only after quality check.** Posting a receipt
  requires the WO in QC_PENDING **and** a PASS `qc_inspection` with
  `reference_type = "WORK_ORDER"` on that WO. Receipt qty is capped at the
  planned qty — over-receipt fails the whole posting.
- **Issue cap:** Σ issued per raw SKU ≤ BOM requirement
  `qty_per_unit × qty_planned × (1 + scrap_pct/100)`; the raw SKU must be on
  the WO's BOM. With the demo below (1 per unit, 5 planned, 0% scrap) the cap
  is 5.
- **One ACTIVE BOM per FG SKU.** Activating a second BOM for the same SKU
  fails until the first is archived. BOM lines change only while DRAFT; a
  change means a new BOM version (new row, new version number). Duplicate
  (tenant, FG SKU, version) → 409.
- **Costs are recorded as entered (v1).** `TotalCost` is always computed by the
  domain as Material + Labour + Overhead, never supplied. `CostingBasis`
  defaults to `WEIGHTED_AVERAGE` (Gate G1). One cost record per WO — a second
  record → 409, update instead. Automatic material-cost roll-up from issues
  needs Inventory valuation — a later step, not invented.
- **Subcontracting:** a subcontractor is one row per (tenant, supplier);
  create → 409 if already registered. Orders: DRAFT → SENT → RECEIVED →
  CLOSED, CANCELLED from DRAFT/SENT only. Orders never move stock themselves;
  subcontracted goods return through a production receipt on the parent WO.
- **Cross-service ids are NOT validated** (SkuId, UomId, supplier): no
  in-process way to check them. Use real SKU ids from the Catalog check so
  the chain stays real (create a raw-material SKU and a MAKE finished-goods
  SKU there first — see Step 2).
- Wrong-state transitions return **400**; uniqueness / in-use guards return
  **409**. WorkCentre delete is unguarded in v1 (no table references work
  centres yet); subcontractor delete is guarded (live orders → 409).

## Path A — Docker (recommended, ~10 minutes)

Schema file is bundled in this zip under `sql/` — a fresh extraction runs
standalone, no framework folder alongside needed. It is a verbatim copy of
`anaya-backend-framework/sql/05_production.sql`.

```bash
cd anaya-service-template
# Schema is NOT run by docker-compose. Run it once, against the container's
# Postgres (dev credentials are in docker/docker-compose.yml):
docker compose -f docker/docker-compose.yml up -d postgres rabbitmq redis
psql -h localhost -U anaya -d anaya_production -f sql/05_production.sql
# Expect: 14 tables. Check with:
#   SELECT count(*) FROM information_schema.tables
#    WHERE table_schema NOT IN ('pg_catalog','information_schema');
docker compose -f docker/docker-compose.yml up -d --build production-api
curl http://localhost:5005/health/ready   # expect 200 once Postgres answers
```

## Path B — Local Postgres, no Docker

```bash
createdb anaya_production
psql -d anaya_production -f sql/05_production.sql
# Point the API at YOUR Postgres (do not use the placeholder credentials in
# appsettings.json). Bash:
export ConnectionStrings__Production="Host=localhost;Database=anaya_production;Username=<you>;Password=<yours>"
# PowerShell: $env:ConnectionStrings__Production="Host=localhost;Database=anaya_production;Username=<you>;Password=<yours>"
dotnet run --project src/Services/Production/Anaya.Production.Api
# In a second terminal: curl http://localhost:5005/health/ready  # expect 200
```

RabbitMQ is optional on this path: with no broker the relay retries forever
without crashing the API. The outbox row will stay `PENDING` until a broker is
up — that is expected, not a failure.

## Step 1 — Tests (proves handlers, validators, domain + outbox writes)

```bash
cd tests/Anaya.Production.Tests
# Bash:
export PRODUCTION_TEST_CONNECTION="Host=localhost;Database=anaya_production;Username=<you>;Password=<yours>"
# PowerShell: $env:PRODUCTION_TEST_CONNECTION="Host=localhost;Database=anaya_production;Username=<you>;Password=<yours>"
dotnet test
```

Expect: **191 unit tests pass; the 6 database tests pass** (they skip, not
fail, if the connection string is missing — a skip here means the string was
not picked up, so re-check the export). The database tests prove WO create →
outbox row with the real id, duplicate BOM version → Conflict, receipt
posting quantities into the saved WO, and a cost record storing
`WEIGHTED_AVERAGE` with total = material + labour + overhead.

## Step 2 — Run one work order end-to-end through the API

Get a token first (see Auth above), then Swagger: http://localhost:5005/swagger
— POST in this order, copying the `id` out of each response. First create two
SKUs in Catalog (port 5002, same token): a raw-material SKU
(`SKU-RAW-001`, "Soy Wax 1kg", BUY) and a finished-goods SKU
(`SKU-FG-001`, "Soy Candle", MAKE). Copy both ids.

1. `POST /api/boms`
   `{"fgSkuId":"<fg-sku-id>","version":1,"effectiveFrom":"2026-12-04","lines":[{"rawSkuId":"<raw-sku-id>","uomId":null,"qtyPerUnit":1,"scrapPct":0}]}`
   Expect 201; copy the BOM `id`. Then `POST /api/boms/{id}/activate`
   (empty body) — expect 200, status ACTIVE.
2. `POST /api/work-orders`
   `{"woNumber":"WO-3001","bomId":"<bom-id>","fgSkuId":"<fg-sku-id>","storeId":"<store-id>","qtyPlanned":5,"plannedStart":"2026-12-04T09:00:00Z","plannedEnd":null,"idempotencyKey":"WO-3001-1"}`
   Expect 201; copy the WO `id`. The `storeId` is the store (or plant) that
   runs the order — the receipt and issue events carry it, so Inventory knows
   which store's stock moves. (Added 2026-12-04: the first build had no store
   on the work order, so the two Inventory consumers could not be wired.)
3. `POST /api/work-orders/{id}/release` (empty body) — expect 200.
   Then `POST /api/work-orders/{id}/start` (empty body) — expect 200,
   status IN_PROGRESS. (If you skip start, the first issue auto-starts it.)
4. `POST /api/raw-material-issues`
   `{"woId":"<wo-id>","rawSkuId":"<raw-sku-id>","qtyIssued":5,"issuedBy":null}`
   Expect 201. Issuing 6 must fail 400 (over the BOM cap of 5).
5. `POST /api/work-orders/{id}/submit-for-qc` (empty body) — expect 200,
   status QC_PENDING.
6. `POST /api/qc-inspections`
   `{"referenceType":"WORK_ORDER","referenceId":"<wo-id>","inspector":null,"result":"PASS","remarks":null}`
   Expect 201.
7. `POST /api/production-receipts`
   `{"woId":"<wo-id>","fgSkuId":"<fg-sku-id>","qtyReceived":5,"batchId":null}`
   Expect 201. Receiving 6 must fail 400 (over the planned qty).
8. `POST /api/work-orders/{id}/complete` (empty body) — expect 200,
   status COMPLETED.
9. `POST /api/production-costs`
   `{"woId":"<wo-id>","materialCost":100,"labourCost":20,"overheadCost":10,"costingBasis":null}`
   Expect 201 with total 130 and basis WEIGHTED_AVERAGE. A second cost
   record for the same WO must fail 409.
10. `GET /api/work-orders/{id}` — expect status COMPLETED. Try one call
    without the token to confirm the 401: `GET /api/boms` with no
    `Authorization` header must return 401.

## Step 3 — Verify in the database (the proof)

```sql
-- the BOM, WO and receipt landed
SELECT fg_sku_id, version, status FROM production.boms WHERE version = 1;
SELECT wo_number, status, qty_planned, qty_produced FROM production.work_orders WHERE wo_number = 'WO-3001';
SELECT wo_id, fg_sku_id, qty_received FROM production.production_receipts WHERE wo_id = '<wo-id>';
SELECT wo_id, total_cost, costing_basis FROM production.production_costs WHERE wo_id = '<wo-id>';
-- the outbox events were written in the same transactions, then published
SELECT event_type, aggregate_id, status, published_at FROM production.outbox_events
 ORDER BY occurred_at DESC LIMIT 8;
```

Expect: `ProductionBomCreated`, `ProductionWorkOrderCreated`,
`ProductionWorkOrderReleased`, `ProductionRawMaterialIssued`,
`ProductionWorkOrderCompleted` and `ProductionReceiptPosted` rows, each with
the real aggregate id. `status = PUBLISHED` within ~5 seconds if RabbitMQ is
up (the relay polls every 5s); `PENDING` if no broker is running.

## If anything fails — paste this back to Rio

- The step number above, the exact command you ran, and the full error text.
- `SELECT version();` (PostgreSQL version) and `dotnet --version`.
- If a call returns 401, say which call and whether the token came from the
  Identity login in the Auth section above — do not edit the code to work
  around auth first.
- Do not edit the SQL or the code to work around it first — a fix may belong
  in the conventions/template, so all future services stay consistent.

## After this passes

Production is proven: the first service that turns raw materials into
finished goods, and the producer of the `ProductionReceiptPosted` and
`ProductionRawMaterialIssued` events Inventory will consume. Next in the
agreed order: **Inventory (5006)** — stock ledger, balances, ATP, cycle
counts. The five exit checks run from the same machine session: Identity on
5001, Catalog on 5002, Pricing on 5003, Procurement on 5004, Production on
5005.

## Slice 13 addendum — Production completion (2026-12-20, NOT live-proven)
Run Slice 13 block in `sql/05_production.sql` once; re-seed permissions
(95) + re-login. Verify: `POST /api/engines/mrp` explodes multi-level
BOM with scrap + netting and refuses a BOM cycle; routing add/progress
moves WIP to COMPLETED at planned qty; `GET /api/engines/capacity-board`
flags overload; subcontract MATERIAL_ISSUE without challan is refused,
receipt beyond issued qty is refused (17.8 unconfirmed standard shape);
`POST /api/engines/work-orders/{id}/cost-variance`
(production.costing.close) computes variance + unit cost; production
actual replay with same document key is a duplicate no-op.
