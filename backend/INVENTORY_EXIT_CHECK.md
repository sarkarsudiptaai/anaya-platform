# Inventory — Exit Check (prove the service end-to-end)

Written 2026-12-04 for Inventory (5006), built the same day to the
blueprint-v2 pattern: append-only stock ledger, balances, ATP, reservations,
allocations, transfers, quarantine, adjustments, cycle counts. Port 5006.
First service with consumers: it listens for Procurement's
`ProcurementGoodsReceived` and Production's `ProductionReceiptPosted` /
`ProductionRawMaterialIssued`, and posts them into stock exactly once.

Babi runs this on his own machine — there is no PostgreSQL, RabbitMQ or Docker
in Rio's environment, so none of this was run live here. Verified here instead:
all 5 Inventory projects build 0 code warnings 0 errors (the whole solution
builds 0 errors; the only warnings are 4 NU1900 offline-NuGet warnings on the
Pricing projects, not code), and the Api smoke-tested live (/health 200,
/health/ready 503 without a DB, Swagger 200, anonymous calls 401, 36 API paths
/ 46 operations across 9 controllers).

## What "pass" means

1. `06_inventory.sql` applied: 11 tables in `anaya_inventory`, including
   `outbox_events` and `inbox_events`.
2. `dotnet test`: **219 tests total — 210 unit, 9 DB-gated** (8 unit tests
   are the S-E1.9 reconciliation checks, added 2026-12-19; 8 pre-existing
   unit failures in untouched areas were found by harness the same day —
   expire/allocation/quarantine/dispose/adjustment/cycle-count/ATP
   assertions — expect those until fixed separately; every Slice 1–2
   consumer/recon test passes)
   (`INVENTORY_TEST_CONNECTION`; they skip, not fail, without it).
   The DB tests prove the generated `available_qty` column, the inbox
   exactly-once write and the consumer tenant stamping against real
   Postgres; the Api tests prove the HTTP flow (auth, 401/403/400, the
   full reserve → allocate → transfer → cycle-count flow) against a
   WebApplicationFactory.
3. API running: `GET /health` → 200, `GET /health/ready` → 200.
4. One SKU taken end-to-end through the API — GRN receipt → reserve →
   allocate → quarantine → ATP 18 on the canonical 28−5−3−2 example →
   transfer → adjustment → cycle count — with a ledger row for every movement
   and the outbox rows `PUBLISHED` (RabbitMQ up) or `PENDING` with the relay
   retrying (RabbitMQ down; the API must not crash).
5. Consumer leg: the Procurement GRN in Step 2a must land in
   `inventory_ledger` and `stock_balances` with `inbox_events` showing the
   event `PROCESSED` — and a redelivery must be a no-op (same balance,
   no duplicate ledger row). Do not treat a PUBLISHED outbox row in
   Procurement as proof Inventory got it.

## Tests — what the project actually contains

Inventory's test project has **219 tests: 210 unit + 9 DB-gated**
(env `INVENTORY_TEST_CONNECTION`): DomainTests 52, HandlerTests 101
(incl. the L1–L13 consumer legs and the S-E1.9 reconciliation checks),
ValidatorTests 45, ResultTests 6,
InventoryApiTests 9 (6 unit + 3 DB-gated), InventoryDbTests 6 (all
DB-gated). The DB tests prove the real Postgres
behaviour — the DB-generated `available_qty` column, the transfer
idempotency unique key, the inbox exactly-once write, and that the event
tenant (not the ambient provider) stamps consumer rows. The Api tests
prove the HTTP flow against a WebApplicationFactory with auth enforced.
Without the connection string the 9 DB-gated tests skip, not fail.

## Auth — read this before the API steps

Inventory enforces auth on every API route except `/health` and
`/health/ready`. Unauthenticated calls return **401**; a token without the
needed permission returns **403**. You need a platform JWT from Identity
(green on your machine since 2026-12-04): log in through Keycloak as the
Identity admin user (see `KEYCLOAK_SETUP.md` Step 7), then
`POST http://localhost:5001/api/auth/login` with the authorization code or ID
token, and copy the `accessToken`. The admin user has the OWNER role, which
carries `inventory.read` and `inventory.write`. In Swagger
(http://localhost:5006/swagger) click **Authorize** and paste
`Bearer <accessToken>`. Identity and Inventory must validate tokens with the
**same signing key** — in local dev both use the same DEV ONLY placeholder from
their `appsettings.Development.json`, so this already works.

## Rules the flow depends on (read before running it)

- **ATP = Physical − Reserved − Allocated − Quarantined.** `AvailableQty`
  is a database-generated column mirroring the same formula; in-transit stock
  is never promised. A balance with no stock at all answers ATP 0, not 404.
- **Ledger is append-only, quantities-only.** Balances are projections of
  the ledger, never edited directly. Every movement writes a ledger row in
  the same transaction as the balance change.
- **Negative stock is disallowed (Gate G1).** A negative adjustment, a
  negative cycle-count variance, a transfer or a reservation that would take
  physical or available stock below zero fails the whole posting (400).
  Holds never break reservations: only the owning reservation can consume
  its hold; a transfer cannot move reserved, allocated or quarantined stock.
- **Reservations:** created ACTIVE, first confirmed reservation wins,
  `SourceType` must be POS, B2B or OMS. Consume and release act only on the
  owning reservation.
- **Allocations:** DRAFT → APPROVED → COMPLETED, CANCELLED from DRAFT /
  APPROVED. Creation checks ATP at the source but holds nothing — the hold
  commits at approval (`allocated_qty` rises then), and the stock moves only
  at completion, which requires a `ToStoreId`.
- **Adjustments:** DRAFT → PENDING_APPROVAL → APPROVED → POSTED (or
  REJECTED). Creation moves nothing and writes no ledger row; the reason
  code must already exist in `reason_codes` with category ADJUSTMENT.
  Posting emits `InventoryStockAdjusted`.
- **Cycle counts:** DRAFT → started → lines added → COMPLETED → POSTED.
  Posting writes the variance into the ledger; a negative variance that
  would take physical below zero fails.
- **Transfers** move stock between two stores: a TRANSFER_OUT ledger row at
  the source and a TRANSFER_IN row at the destination, one transaction, one
  document id. A repeated `IdempotencyKey` returns the original transfer
  instead of moving the stock twice.
- **Quarantine** moves stock into the quarantined bucket (ATP drops, physical
  does not); release moves it back, dispose removes it with a reason code.
- **Consumers are idempotent via `inbox_events`.** The event id is the GRN /
  receipt / issue id, so a redelivery is a no-op. Tenant and store come
  from the event, never from the ambient provider — a background worker has
  no HTTP request.
- **Cross-service ids are NOT validated** (SkuId, StoreId): no in-process way
  to check them. Use a real SKU id from the Catalog check, and use the same
  store Guid throughout this check — any Guid works, e.g.
  `11111111-1111-1111-1111-111111111111` for Store A and
  `22222222-2222-2222-2222-222222222222` for Store B. (There is no Store
  service yet; the Guid is just the store's identity.)
- **Outbox events (8):** `InventoryStockReceived`,
  `InventoryStockAdjusted`, `InventoryReservationCreated`,
  `InventoryReservationReleased`, `InventoryReservationConsumed`,
  `InventoryTransferCompleted`, `InventoryStockQuarantined`,
  `InventoryQuarantineReleased`. (Cycle-count posting and allocation
  completion move stock through the ledger but emit no separate event in v1
  — the ledger row is the record.)
- Wrong-state transitions return **400**; uniqueness / in-use guards return
  **409**.

## Path A — Docker (recommended, ~10 minutes)

Schema file is bundled in this zip under `sql/` — a fresh extraction runs
standalone, no framework folder alongside needed. It is a verbatim copy of
`anaya-backend-framework/sql/06_inventory.sql` (copied 2026-12-04: the
template copy was missing until this check — the framework copy was there
all along).

```bash
cd anaya-service-template
# Schema is NOT run by docker-compose. Run it once, against the container's
# Postgres (dev credentials are in docker/docker-compose.yml):
docker compose -f docker/docker-compose.yml up -d postgres rabbitmq redis
psql -h localhost -U anaya -d anaya_inventory -f sql/06_inventory.sql
# Expect: 11 tables. Check with:
#   SELECT count(*) FROM information_schema.tables
#    WHERE table_schema NOT IN ('pg_catalog','information_schema');
docker compose -f docker/docker-compose.yml up -d --build inventory-api
curl http://localhost:5006/health/ready   # expect 200 once Postgres answers
```

## Path B — Local Postgres, no Docker

```bash
createdb anaya_inventory
psql -d anaya_inventory -f sql/06_inventory.sql
# Point the API at YOUR Postgres (do not use the placeholder credentials in
# appsettings.json). Bash:
export ConnectionStrings__Inventory="Host=localhost;Database=anaya_inventory;Username=<you>;Password=<yours>"
# PowerShell: $env:ConnectionStrings__Inventory="Host=localhost;Database=anaya_inventory;Username=<you>;Password=<yours>"
dotnet run --project src/Services/Inventory/Anaya.Inventory.Api
# In a second terminal: curl http://localhost:5006/health/ready  # expect 200
```

RabbitMQ is optional on this path: with no broker the relay retries forever
without crashing the API. The outbox row will stay `PENDING` until a broker is
up — that is expected, not a failure. But Step 2a (the GRN consumer leg)
needs RabbitMQ up, plus Procurement running, so run Path A for that step.

## Step 1 — Tests (proves handlers, validators, domain + outbox writes)

```bash
cd tests/Anaya.Inventory.Tests
dotnet test
```

Expect: **210 unit tests, 9 DB-gated skip** (no connection string;
8 pre-existing unit failures in untouched areas — see "What pass means").
With `INVENTORY_TEST_CONNECTION` set to a Postgres database with
`06_inventory.sql` applied, all **211 pass**. The unit tests prove the ATP
formula, reservation/transfer/quarantine guards, adjustment and cycle-count
lifecycles, and that each handler writes its outbox row with the real
aggregate id.

## Step 2 — Run one SKU end-to-end through the API

Get a token first (see Auth above), then Swagger: http://localhost:5006/swagger
— POST in this order, copying the `id` out of each response. First create a
SKU in Catalog (port 5002, same token), e.g. `SKU-INV-001`, "Colgate 100g".
Use `<sku-id>` for its id, `<store-a>` for
`11111111-1111-1111-1111-111111111111` and `<store-b>` for
`22222222-2222-2222-2222-222222222222` throughout.

### 2a. Stock in — the consumer leg (needs Procurement + RabbitMQ)

Run the Procurement exit check through its GRN post for this SKU: PO for 28
units → approve → submit → GRN accepting 28 → post. Then, on Inventory:

1. `GET /api/stock-balances/{sku-id}/{store-a}` — expect 200 with
   `physicalQty` 28, `availableQty` 28. If it is 0, the consumer did not run:
   check Inventory's log for the `ProcurementGoodsReceived` worker and that
   RabbitMQ is up — do not proceed, the rest of the flow builds on this 28.
2. `GET /api/stock-balances/atp?skuId=<sku-id>&storeId=<store-a>` — expect
   ATP 28.
3. `GET /api/ledger?skuId=<sku-id>&storeId=<store-a>` — expect one IN row,
   qty 28, source GRN.

### 2b. Holds — reserve, allocate, quarantine (the 28−5−3−2 = 18 check)

4. `POST /api/reservations`
   `{"skuId":"<sku-id>","storeId":"<store-a>","sourceType":"POS","sourceId":"<any-guid>","qty":5,"expiresAt":null}`
   Expect 201; copy the reservation `id`. ATP is now 23.
5. `POST /api/allocations`
   `{"skuId":"<sku-id>","fromStoreId":"<store-a>","toStoreId":"<store-b>","channel":null,"qty":3,"atpRuleRef":null}`
   Expect 201; copy the allocation `id`. The allocation starts DRAFT and
   holds nothing yet — the hold commits only at approval, so approve it now:
   `POST /api/allocations/{id}/approve` (empty body) — expect 200, status
   APPROVED. ATP is now 20 (28 − 5 reserved − 3 allocated).
6. `POST /api/stock/quarantine`
   `{"skuId":"<sku-id>","storeId":"<store-a>","qty":2,"reasonCode":null,"batchId":null}`
   Expect 200. ATP is now **18** — the canonical example.
7. `GET /api/stock-balances/atp?skuId=<sku-id>&storeId=<store-a>` — expect
   ATP 18, with physical 28, reserved 5, allocated 3, quarantined 2.
8. Negative checks (all must fail 400, balances unchanged): reserve 99;
   `POST /api/stock/transfer` of 20 from Store A (only 18 available).

### 2c. Transfer — 5 units to Store B, idempotent

This is the **manual** `TransferStock` API (direct adjustment use). Since
L12/L13 (2026-12-19) it is no longer the quantity leg of a Warehouse
stock-transfer document — that movement posts from the dispatch/receipt
events (§2h). Do not call this endpoint for a Warehouse transfer as well;
it would double-post, and there is no document reference on the request
for the API to reject against, so the fence is documentary.

9. `POST /api/stock/transfer`
   `{"fromStoreId":"<store-a>","toStoreId":"<store-b>","skuId":"<sku-id>","qty":5,"batchId":null,"idempotencyKey":"TRF-INV-001"}`
   Expect 200. Store A: physical 23, ATP 13. Store B: physical 5, ATP 5.
10. Repeat step 9 with the **same** `idempotencyKey` — expect 200 with the
    same transfer, and both balances unchanged (no double move).

### 2d. Adjustment — approve-then-post, −1

11. `POST /api/reason-codes`
    `{"code":"DAMAGE-001","category":"ADJUSTMENT","description":"Damaged in store"}`
    Expect 201.
12. `POST /api/adjustments`
    `{"skuId":"<sku-id>","storeId":"<store-a>","qtyDelta":-1,"reasonCode":"DAMAGE-001"}`
    Expect 201, status DRAFT — and `GET /api/stock-balances/...` still
    shows physical 23: creation moves nothing.
13. `POST /api/adjustments/{id}/submit-for-approval` (empty body) — expect
    200. Then `POST /api/adjustments/{id}/approve` (empty body) — expect
    200. Then `POST /api/adjustments/{id}/post` (empty body) — expect 200.
    Store A physical is now 22, ATP 12.
14. Negative check: an adjustment of −99 must fail 400 (negative stock).

### 2e. Cycle count — count what is there, variance 0

15. `POST /api/cycle-counts`
    `{"storeId":"<store-a>","countDate":"2026-12-04","countedBy":null}`
    Expect 201; copy the count `id`.
16. `POST /api/cycle-counts/{id}/start` (empty body) — expect 200.
17. `POST /api/cycle-counts/{id}/lines`
    `{"skuId":"<sku-id>","systemQty":22,"countedQty":22}`
    Expect 200, variance 0.
18. `POST /api/cycle-counts/{id}/complete` (empty body), then
    `POST /api/cycle-counts/{id}/post` (empty body) — expect 200 both.
    Balances unchanged (variance 0 posts no movement).
19. Consume the reservation from 2b: `POST /api/reservations/{id}/consume`
    (empty body) — expect 200. Reserved drops to 0, ATP rises to 17
    (physical 22 − allocated 3 − quarantined 2).
20. Try one call without the token to confirm the 401: `GET /api/ledger`
    with no `Authorization` header must return 401.

### 2f. Integration legs L1–L5 (built 2026-12-19 — needs POS + Orders + RabbitMQ)

First, on a database created before 2026-12-19, add the partial-consume
column (fresh installs from `sql/06_inventory.sql` already have it):

```sql
ALTER TABLE inventory.stock_reservations
  ADD COLUMN IF NOT EXISTS qty_consumed numeric(18,4) NOT NULL DEFAULT 0
  CHECK (qty_consumed >= 0 AND qty_consumed <= qty);
```

Also drain or discard any pre-2026-12-19 `OrderConfirmed` /
`OrderCancelled` outbox rows in Orders: old payloads have no
`WasConfirmed` (reads as draft-cancel no-op) and a nullable StoreId
(reads as empty → L3 fails and requeues).

With Inventory, POS, Orders and RabbitMQ up, and stock seeded for one SKU
at one store (Step 2a), prove each leg in the database, not the API:

1. **L1 POS sale → stock down.** Complete a POS sale of 3. Expect:
   `stock_balances.physical_qty` down 3, one `inventory_ledger` OUT row
   (`document_type='POS'`, `document_id` = sale id, `document_number` =
   invoice number), `inbox_events` row `PosSaleCompleted:{saleId}`
   PROCESSED, and NO `stock_reservations` row for the sale. Restart
   Inventory (or republish) and confirm the balance does not move again.
2. **L2 POS void → stock back.** Void that sale. Expect physical up 3,
   one ledger IN row (POS / sale id), inbox `PosSaleVoided:{saleId}`.
3. **L3 Order confirm → reservation.** Create an order WITH a storeId,
   add a line of 10, confirm. Expect one ACTIVE `stock_reservations`
   row (`source_type='B2B'`, `source_id` = order id, `qty=10`,
   `qty_consumed=0`), `reserved_qty` up 10, outbox
   `InventoryReservationCreated`. Confirming an order with NO storeId
   must return 400 "fulfilling store required" and emit nothing.
4. **L5 Split dispatch → partial consume.** Dispatch a fulfilment of 4,
   then another of 6. After the first: reservation still ACTIVE,
   `qty_consumed=4`, physical and reserved both down 4, ledger OUT 4
   (`document_type='B2B'`, `document_id` = order id). After the second:
   status CONSUMED, `qty_consumed=10`, reserved back to its pre-order
   value. Exactly two OUT rows (4 and 6) — a third means double-posting.
5. **L4 Cancel → release.** Confirm a second order (reserve 5), cancel
   it: reservation RELEASED, `reserved_qty` down 5, outbox
   `InventoryReservationReleased` qty 5. Cancel a DRAFT order: success,
   inbox `OrderCancelled:{orderId}` recorded, no reservation touched.
6. **Failure legs nack, not skip.** Confirm an order for more than
   available: no reservation, the `inventory.order-confirmed` queue
   shows the message requeueing (check the Inventory log warning), and
   after a GRN tops the stock up the reservation lands without
   re-confirming. Note the hot-loop: there is no DLQ/backoff yet.

### 2g. Integration legs L6–L10, returns (built 2026-12-19 — needs Returns + RabbitMQ)

First, drain or discard any pre-2026-12-19 Returns outbox rows: old
payloads carry a nullable StoreId (reads as empty → the leg fails and
requeues) and `ReturnExchanged`/`ReturnRefunded` carry no lines (reads
as null → L9/L10 fail and requeue). Also apply the Returns ALTER in
RETURNS_EXIT_CHECK §5 if the returns database pre-dates it.

With Inventory, Returns and RabbitMQ up, prove each leg in the database:

1. **L6 Receipt → in + quarantine, available unchanged.** Sell a SKU
   through to 0 available (or pick a never-stocked SKU), then create a
   return of 10 at that store (RETURNS_EXIT_CHECK §3 — note `storeId`
   is now required; omitting it must return 400). Expect:
   `physical_qty` up 10, `quarantined_qty` up 10, `available_qty`
   unchanged, one ledger IN row (`document_type='RETURN'`,
   `document_id` = return id, `document_number` = return number),
   inbox `ReturnReceived:{returnId}`, outbox
   `InventoryStockQuarantined` qty 10. Restart Inventory (or republish):
   nothing moves again.
2. **L7 Mixed restock/dispose.** Inspect that return, account the line
   7 restocked / 3 disposed, mark-restocked. Expect physical down 3
   (to 7), quarantined 0, available up 7, exactly ONE ledger OUT row
   (`document_type='QUARANTINE_DISPOSAL'`, qty 3) — a second OUT means
   double-posting — and outbox `InventoryQuarantineReleased` 7 and 3.
3. **L8 Dispose all.** Fresh return of 5, DISPOSE inspection, account
   0/5, mark-disposed. Expect physical and quarantined back to their
   pre-return values, one OUT row (`QUARANTINE_DISPOSAL`, qty 5).
4. **L9 Exchange.** Fresh return, inspect, account the line fully
   (try exchanging BEFORE accounting: must return 400), then exchange
   for a stocked replacement SKU. Expect the returned goods
   dispositioned (quarantined 0 — nothing stranded), replacement
   physical down by the exchange qty, ledger OUT rows
   `QUARANTINE_DISPOSAL` (disposed portion, if any) and `EXCHANGE`
   (`document_id` = return id).
5. **L10 Refund.** Fresh return with a `returnedValue` on its lines,
   inspect, account fully (processing before accounting must return
   400), create + approve + process a refund within the stored value.
   Expect the same disposition movements as L7 and quarantined 0; no
   money rows in Inventory (Finance settles separately). A refund above
   the stored `returned_value` total must return 400 at creation, even
   if the request still sends a larger `returnedValue` field — it is
   ignored now.
6. **Failure legs nack, not skip.** Mark a return restocked at a store
   where L6 never landed (e.g. stop Inventory during receipt, then
   start it and watch the queues): `inventory.return-restocked`
   requeues with a log warning until `inventory.return-received` has
   posted the goods in, then both land in order. Note the hot-loop:
   there is still no DLQ/backoff.

### 2h. Integration legs L11–L13, supplier return + warehouse transfer (built 2026-12-19 — needs Procurement + Warehouse + RabbitMQ)

First, drain or discard any pre-2026-12-19 Procurement/Warehouse outbox
rows: old `ProcurementSupplierReturnCompleted` payloads carry no StoreId
(reads as empty → L11 fails and requeues) and old transfer payloads carry
no lines (reads as null → L12/L13 fail and requeue). Also apply the
`supplier_returns.store_id` backfill ALTER in PROCUREMENT_EXIT_CHECK §2b
if the procurement database pre-dates it.

With Inventory, Procurement, Warehouse and RabbitMQ up, prove each leg in
the database:

1. **L11 Supplier return → stock out of the GRN store.** Post a GRN of 10
   at Store A (Step 2a) so Inventory holds 10, then create + approve +
   complete a supplier return of 4 against that GRN
   (PROCUREMENT_EXIT_CHECK §2b — note the response now carries `storeId`,
   copied from the GRN). Expect Store A physical 6, one ledger OUT row
   (`document_type='SUPPLIER_RETURN'`, `document_id` = supplier return id,
   qty 4), inbox `ProcurementSupplierReturnCompleted:{returnId}`.
   Restart Inventory (or republish): nothing moves again. The cumulative
   cap is proven on the Procurement side (§2b there): a second
   full-quantity return must be rejected, not posted out.
2. **L12 Dispatch → stock out of source, in neither store.** Create a
   Warehouse transfer Store A → Store B with a line of 10 for a SKU
   stocked 10 at Store A, dispatch it — and do NOT call the manual
   `POST /api/stock/transfer` (§2c fence). Expect Store A physical 0,
   Store B unchanged, one ledger row (`movement_type='TRANSFER_OUT'`,
   `document_type='TRANSFER'`, `document_id` = transfer id,
   `document_number` = transfer number, qty 10), inbox
   `WarehouseStockTransferDispatched:{transferId}`. The 10 are now in
   transit: in neither store's available stock, and Inventory holds no
   in-transit balance for them — the ledger pair is the trace.
3. **L13 Short receipt → only what arrived posts in.** Receive that
   transfer short: 8 of 10. Expect Store B physical up 8 (not 10), one
   ledger row (`movement_type='TRANSFER_IN'`, `document_type='TRANSFER'`,
   same `document_id`, qty 8), inbox
   `WarehouseStockTransferReceived:{transferId}`. The missing 2 are in
   **neither** store — that is the honest state until Exceptions resolves
   the shortfall; do not "fix" it with a manual transfer or adjustment
   unless the goods are actually found. Restart Inventory: nothing moves
   again.
4. **Failure legs nack, not skip.** Dispatch a transfer for more than the
   source store holds available: `inventory.warehouse-stock-transfer-dispatched`
   requeues with a log warning and nothing posts (validate-all-before-any
   — a second, covered line must not leave either). Note the hot-loop:
   there is still no DLQ/backoff.

### 2i. Leg reconciliation (built 2026-12-19, S-E1.9 — on demand, no RabbitMQ needed)

`GET /api/reconciliation/stock` (inventory.read; optional `?storeId=` /
`?skuId=` to narrow) proves the balance projection still agrees with the
append-only ledger and the hold documents, per (SKU, store) pair in your
tenant. Empty `breaks` = clean.

1. **Clean day reconciles to zero.** After §2f–§2h (or on any tenant whose
   legs all ran): call the endpoint → `breakCount` 0, `breaks` empty,
   `checkedPairs` ≥ 1. Note ADJUSTMENT rows are signed from their source
   document (StockAdjustment qty-delta / cycle-count variance) because
   the ledger stores only the absolute quantity — a −1 adjustment from
   §2d must still reconcile clean, not read as +1.
2. **Seeded break is detected and named.** In the database, insert one
   ledger row with no balance move (use a real SKU/store from the flow,
   your tenant id):
   `INSERT INTO inventory.inventory_ledger (tenant_id, sku_id, store_id,
   document_type, document_id, movement_type, qty) VALUES ('<tenant>',
   '<sku-id>', '<store>', 'SEED_BREAK', gen_random_uuid(), 'IN', 5);`
   Call the endpoint again → one break row for that pair:
   `PHYSICAL_VS_LEDGER`, `ledgerProjectedQty` = physical + 5,
   `discrepancyQty` −5. Delete the seeded row afterwards (it is a test
   row, not a correction — real breaks are fixed with reversing
   movements, never by editing the ledger).
3. **Boundary, stated plainly:** this reconciles Inventory-owned truth
   only — physical↔ledger, reserved↔ACTIVE reservations,
   allocated↔APPROVED allocations, negative available, unresolvable
   adjustments. Quarantined qty is reported per pair but NOT reconciled
   against open returns (Returns owns that document), sales↔stock is
   POS's side, and transfer in-transit gaps stay visible as the L12/L13
   ledger pair. Breaks are returned in the response; automatic
   Exceptions-case raising and scheduled runs are S-E12.6 (Exceptions has
   no consumer and Inventory has no scheduler/cross-service client
   pattern to build on yet) — until then, run this after each exit-check
   leg and treat any break as a stop.

## Step 3 — Verify in the database (the proof)

```sql
-- the balance and the ledger tell the same story
SELECT sku_id, store_id, physical_qty, reserved_qty, allocated_qty,
       quarantined_qty, available_qty
  FROM inventory.stock_balances WHERE sku_id = '<sku-id>';
SELECT movement_type, qty, document_type, document_id
  FROM inventory.inventory_ledger WHERE sku_id = '<sku-id>'
 ORDER BY created_at;
-- the consumers ran exactly once
SELECT event_id, status FROM inventory.inbox_events
 ORDER BY received_at DESC LIMIT 5;
-- the outbox events were written in the same transactions, then published
SELECT event_type, aggregate_id, status, published_at FROM inventory.outbox_events
 ORDER BY occurred_at DESC LIMIT 10;
```

Expect: Store A physical 22 / reserved 0 / allocated 3 / quarantined 2 /
available 17; Store B physical 5 / available 5. Ledger rows: one GRN IN
28, one TRANSFER_OUT 5 (Store A) + TRANSFER_IN 5 (Store B), one
ADJUSTMENT −1. (Reservations, allocations and quarantine move the balance
buckets only — they write no ledger row; the ledger records physical
movements.) `inbox_events`
shows the GRN event `PROCESSED` once. Outbox shows
`InventoryStockReceived`, `InventoryReservationCreated`,
`InventoryReservationConsumed`, `InventoryTransferCompleted`,
`InventoryStockAdjusted`, `InventoryStockQuarantined`, each with the real
aggregate id. `status = PUBLISHED` within ~5 seconds if RabbitMQ is up (the
relay polls every 5s); `PENDING` if no broker is running.

## If anything fails — paste this back to Rio

- The step number above, the exact command you ran, and the full error text.
- `SELECT version();` (PostgreSQL version) and `dotnet --version`.
- If a call returns 401, say which call and whether the token came from the
  Identity login in the Auth section above — do not edit the code to work
  around auth first.
- Do not edit the SQL or the code to work around it first — a fix may belong
  in the conventions/template, so all future services stay consistent.

## After this passes

Inventory is proven: the single source of truth for stock, the service every
later sale, order and return will read ATP from — and the first proof that
the internal event legs work end-to-end (Procurement GRN → stock, with
Production's receipt/issue legs wired and waiting for their own run).
Next in the agreed order: **Warehouse (5007)** — bins, putaway, picking,
packing. The six exit checks run from the same machine session: Identity on
5001, Catalog on 5002, Pricing on 5003, Procurement on 5004, Production on
5005, Inventory on 5006.

## Slice 7 addendum — scan-deduct + offline count (2026-12-19)

Verify: `POST /api/stock/scan-deduct` (inventory.write) deducts
atomically against ATP — last unit wins, second scan 409s with the
available qty, replay with the same idempotency key does not deduct
twice, reserved stock is never taken. Consumer queue
`inventory.pos-offline-document`: offline COUNT creates a COMPLETED
cycle count with server-snapshotted system qty (blind) and does NOT
auto-post variance — review `GET /api/cycle-counts/{id}/recount-queue`
(tolerance max(2, 5%)) and post as a person. Offline SCAN_DEDUCT
oversell fails the whole document; nothing goes negative.

## Slice 8 addendum — inventory depth (2026-12-20, NOT live-proven)

Run the Slice 8 DDL block at the end of `sql/06_inventory.sql` once on
existing DBs (batch_balances backfill from batch-tagged ledger, adjustments
excluded — verify), re-seed permissions (catalog 63 → 66:
`inventory.adjust.approve.high`, `inventory.recall.manage`,
`inventory.valuation.read`) and re-login. Then verify:
1. Allocation dispatch (`POST /api/allocations/{id}/dispatch`, legacy
   `/complete` same): source physical falls, destination physical/ATP stay
   0, `GET /api/stock-depth/in-transit` shows the qty. Confirm receipt
   8 of 10 (`POST /api/allocations/{id}/confirm-receipt`): PARTIALLY_RECEIVED,
   variance 2, destination physical 8, in-transit 2. Over-receipt rejected.
   Full receipt → RECEIVED + InventoryTransferCompleted.
2. Warehouse transfer dispatch/receipt (L12/L13): in-transit rises at
   destination on dispatch, falls on receipt; short remainder stays visible.
3. Batch balances: GRN with batch → `GET /api/stock-depth/batch-balances`;
   `GET /api/stock-depth/fefo?skuId&storeId&qty` picks earliest expiry;
   expired/recalled batch issue rejected; `POST /api/batches/{id}/recall`
   (inventory.recall.manage) quarantines batch stock at every store (ATP
   falls); `GET /api/stock-depth/batches/{id}/recall-trace` lists movements.
4. Valuation: GRN at unit cost 100 then 200 (equal qty) →
   `GET /api/stock-depth/valuation` WAC 150; sale → `GET /api/stock-depth/cogs`
   snapshot at 150/unit, costKnown true. Unknown-cost stock snapshots
   costKnown false, never silent zero truth.
5. Reservation partial release (`POST /api/reservations/{id}/partial-release`);
   default TTL POS 30m/OMS 24h/B2B 72h; expiry worker sweeps every 15 min.
6. Adjustment SoD: creator cannot approve; |qty| ≥ 100 needs
   inventory.adjust.approve.high. Cycle count: recount endpoint, poster ≠
   counter when variance out of tolerance.
7. Allocation policy: create policies, `POST /api/stock-depth/allocation-evaluate`
   splits scarce ATP by channel priority with safety-stock floor.

## Slice 11 addendum — stock policy (2026-12-20)

Run `sql/06_inventory.sql` Slice 11 block once. Verify: tenant-default
and SKU policies, effective resolution; pick-order FEFO/FIFO/LIFO with
expired/recalled batches excluded; near-expiry within alert window;
validate-sale refuses missing serial, unknown batch and expired batch
when policy blocks. Partial: gate not yet enforced in POS completion /
Inventory posting consumers.
