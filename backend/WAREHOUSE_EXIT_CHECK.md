# Warehouse (5007) — Exit Check

Run this on your machine, from a fresh extraction of `anaya-service-template.zip`.
It proves Warehouse end to end: warehouses and storage locations, putaways,
picks, and inter-store stock transfers — with the lifecycle guards, the
idempotency key, and the delete guards.

Warehouse owns **no stock quantities**. Inventory (5006) is the source of
truth for stock; Warehouse tracks *where* things are put, picked and moved.
A putaway references a Procurement GRN id and a pick references an Orders
id, but both are supplied by the caller — Warehouse consumes no events and
auto-creates nothing from a GRN.

## 0. Prerequisites

- PostgreSQL running. Create the database and run the schema:
  - `createdb anaya_warehouse`
  - `psql -d anaya_warehouse -f sql/07_warehouse.sql` (10 tables, schema `warehouse`)
- `sql/07_warehouse.sql` is bundled in this zip (see `sql/README.md`).
- Identity (5001) running with Keycloak, and a platform JWT with
  `warehouse.read` / `warehouse.write` — same token flow as
  `IDENTITY_EXIT_CHECK.md`. The OWNER role carries both.
- Start Warehouse: `docker compose up -d warehouse-api` (port 5007), or run
  the Api from the project folder:
  `dotnet run --project src/Services/Warehouse/Anaya.Warehouse.Api -c Release`
  (run it from the Api project folder so appsettings resolve; port 5007).

## 1. Smoke

- `GET /health` → 200. `GET /health/ready` → 503 without a DB, 200 with one.
- `GET /swagger/v1/swagger.json` → 200. Swagger lists **24 `/api` paths,
  36 operations** across 5 controllers.
- Anonymous `GET /api/warehouses`, `/api/stock-transfers` → 401 (the fallback
  authenticated-user policy). A token with only `warehouse.read` calling
  `POST /api/warehouses` → 403.

## 2. Tests

```bash
cd tests/Anaya.Warehouse.Tests
dotnet test
```

Expect: **173 tests total — 163 unit pass, 10 DB-gated**
(env `WAREHOUSE_TEST_CONNECTION`; they skip, not fail, without it).
The DB tests prove the unique constraints (warehouse code, transfer number,
idempotency key), FK enforcement, the tenant filter, and the inbox
exactly-once write against real Postgres. The Api tests prove the HTTP flow
below against a WebApplicationFactory with auth enforced.

## 3. One warehouse end to end

Get a token first (see §0), then Swagger: http://localhost:5007/swagger —
POST in this order, copying the `id` out of each response. Use a real SKU id
from the Catalog check for `<sku-id>`, a real GRN id from the Procurement
check for `<grn-id>`, and any Guids for the two stores.

1. Warehouse: `POST /api/warehouses`
   `{"code":"WH-MAIN","name":"Main Warehouse","storeId":null,"address":null}`
   → 201; copy `id` as `<warehouse-id>`.
2. Location: `POST /api/storage-locations`
   `{"warehouseId":"<warehouse-id>","code":"A-01","zone":"Zone A","capacity":100}`
   → 201; copy `id` as `<location-id>`. (Capacity is a planning figure; it
   is not enforced against stock.)
3. Putaway: `POST /api/putaways`
   `{"grnId":"<grn-id>","warehouseId":"<warehouse-id>","putawayDate":"2026-12-04"}`
   → 201, `status` DRAFT; copy `id` as `<putaway-id>`.
4. Line: `POST /api/putaways/<putaway-id>/lines`
   `{"skuId":"<sku-id>","locationId":"<location-id>","qty":5}` → 200.
5. `POST /api/putaways/<putaway-id>/start` → 200.
   `POST /api/putaways/<putaway-id>/complete` → 200, `status` COMPLETED.
6. Wrong-state: `POST /api/putaways/<putaway-id>/complete` again → **400**.
   (Putaways have no CANCELLED state in the DDL and no delete.)
7. Pick: `POST /api/picks`
   `{"orderId":"<any-guid>","warehouseId":"<warehouse-id>","picker":null}`
   → 201; copy `id` as `<pick-id>`.
8. Line: `POST /api/picks/<pick-id>/lines`
   `{"skuId":"<sku-id>","locationId":"<location-id>","qtyPicked":2}` → 200.
   (Short picks are recorded as-is.)
9. `POST /api/picks/<pick-id>/start` → 200.
   `POST /api/picks/<pick-id>/complete` → 200, `status` COMPLETED.
10. Transfer: `POST /api/stock-transfers`
    `{"transferNumber":"TRF-1","fromStoreId":"<store-a>","toStoreId":"<store-b>","idempotencyKey":null}`
    → 201; copy `id` as `<transfer-id>`.
11. Line: `POST /api/stock-transfers/<transfer-id>/lines`
    `{"skuId":"<sku-id>","qty":5}` → 200; copy the line `id`.
12. `POST /api/stock-transfers/<transfer-id>/dispatch` → 200,
    `status` IN_TRANSIT.
13. Short receipt (4 of 5): `POST /api/stock-transfers/<transfer-id>/receive`
    `{"lines":[{"transferLineId":"<line-id>","qtyReceived":4}]}` → 200,
    `status` RECEIVED.
14. `GET /api/stock-transfers/<transfer-id>/lines` → `total` 1,
    `qtyReceived` 4.
15. Wrong-state: create a second transfer with a line, then
    `POST /api/stock-transfers/<draft-id>/receive` before dispatch → **400**.
16. Over-receipt: dispatch that second transfer, then receive 6 of 5
    → **400**.
17. Idempotency: `POST /api/stock-transfers` with the same `transferNumber`
    `TRF-1` → **409**. (A repeated `idempotencyKey` returns the original
    transfer instead of creating a second one.)

## 3b. Transfer quantity leg L12/L13 (built 2026-12-19 — needs Inventory + RabbitMQ)

Dispatch and receipt events now carry their lines
(`WarehouseStockTransferDispatched` sent SkuId/Qty,
`WarehouseStockTransferReceived` SkuId/QtyReceived), and Inventory posts
the quantities: out of the source store at dispatch, into the destination
at receipt (INVENTORY_EXIT_CHECK §2h steps 2–3). The manual Inventory
`POST /api/stock/transfer` API is **no longer this document's quantity
leg** — direct adjustments only; calling it for a Warehouse transfer as
well double-posts, and there is no document reference on that request
for Inventory to reject against, so the fence is documentary.

First drain or discard pre-2026-12-19 transfer outbox rows: they carry
no lines, so Inventory's L12/L13 legs fail and requeue on them.

Prove it against a SKU stocked 10 at Store A in Inventory:

1. Transfer Store A → Store B, line qty 10, dispatch (§3 steps 10–12
   shape). Check the `WarehouseStockTransferDispatched` outbox payload
   carries `lines` with the SKU and qty 10. In Inventory: Store A
   physical 0, Store B unchanged — the 10 are in transit, in neither
   store's available stock (Inventory holds no in-transit balance; the
   `TRANSFER` ledger pair keyed by the transfer id is the trace). Do
   **not** call the manual transfer API.
2. Receive short, 8 of 10 (§3 step 13 shape). The
   `WarehouseStockTransferReceived` payload must carry `qtyReceived` 8.
   In Inventory: Store B physical up 8 only. The missing 2 are in
   neither store until Exceptions resolves the shortfall — that gap is
   the honest state, not a bug to paper over with a manual entry.
3. Dispatch a transfer for more than the source holds available:
   Warehouse still records the dispatch (it owns the document, not the
   quantities), but Inventory's
   `inventory.warehouse-stock-transfer-dispatched` queue requeues with a
   log warning and posts nothing until stock exists. That divergence is
   visible, never silent — resolve the stock, don't retype quantities.

## 4. Delete guards

- `DELETE /api/storage-locations/<location-id>` → **409** (putaway and pick
  lines still reference it).
- `DELETE /api/warehouses/<warehouse-id>` → **409** (locations, putaways and
  picks still reference it).
- Create a second warehouse with no children, then
  `DELETE /api/warehouses/<empty-id>` → **204**.
- `DELETE /api/warehouses/<unknown-guid>` → **404**.
- Documents have no delete: picks and transfers cancel
  (`POST /api/picks/{id}/cancel`, `POST /api/stock-transfers/{id}/cancel`),
  putaways have no cancel.

## 5. Verify in the database (the proof)

```sql
-- the documents and their lines
SELECT code, status FROM warehouse.warehouses;
SELECT code, zone FROM warehouse.storage_locations;
SELECT status FROM warehouse.putaways;
SELECT sku_id, qty FROM warehouse.putaway_lines;
SELECT status FROM warehouse.picks;
SELECT transfer_number, status FROM warehouse.stock_transfers;
SELECT qty, qty_received FROM warehouse.stock_transfer_lines;
-- the outbox events were written in the same transactions, then published
SELECT event_type, aggregate_id, status, published_at FROM warehouse.outbox_events
 ORDER BY occurred_at DESC;
```

Expect: one warehouse, one location, one COMPLETED putaway (line qty 5), one
COMPLETED pick (line qtyPicked 2), one RECEIVED transfer (line 5 / received
4). Outbox shows `WarehouseCreated`, `WarehousePutawayCompleted`,
`WarehousePickCompleted`, `WarehouseStockTransferDispatched`,
`WarehouseStockTransferReceived` — each with the real aggregate id.
`status = PUBLISHED` within ~5 seconds if RabbitMQ is up (the relay polls
every 5s); `PENDING` if no broker is running. The `inbox_events` table
exists but stays empty: Warehouse publishes only and consumes nothing.

## 6. Notes and limits

- **Lifecycles:** Putaway DRAFT → IN_PROGRESS → COMPLETED (no cancel, no
  delete). Pick DRAFT → IN_PROGRESS → COMPLETED, CANCELLED from
  DRAFT/IN_PROGRESS. Stock transfer DRAFT → IN_TRANSIT → RECEIVED,
  CANCELLED from DRAFT only. `transfer_number` and `idempotency_key` are
  globally unique per the DDL (not per tenant). A receipt must cover every
  line of the transfer and each line id must belong to it; over-receipt is
  forbidden, short receipt is allowed.
- **Line-location rule:** a putaway/pick line's location must belong to the
  parent document's warehouse, else 400.
- **No consumers, by design:** Warehouse creates putaways/picks/transfers
  as documents of its own, with the GRN/order ids supplied by the caller.
  Inventory posts the stock for GRNs and, since L12/L13 (2026-12-19), for
  store-to-store transfers from the dispatch/receipt event lines (§3b) —
  the manual Inventory transfer API is fenced to direct adjustments.
  Auto-creating putaways from `ProcurementGoodsReceived` would still
  invent cross-service behaviour not in the SQL or the blueprint.
  If a future phase wants GRN → putaway auto-creation, it is a design
  decision to take then. The tenant-override registration
  (`IOverrideableTenantProvider`, blueprint §7) is already in place for
  the moment a consumer is added.
- **Tests:** 173 total (163 unit + 10 DB-gated, env
  `WAREHOUSE_TEST_CONNECTION`). `dotnet test` cannot run in this VM (the
  sandbox redirects .NET localhost TCP, so vstest's testhost never
  connects) — run it on your machine. The 10 DB-gated tests skip, not
  fail, without the connection string.
- **Not verified here:** DB-backed behaviour, authenticated calls, and
  outbox publish — no Postgres/RabbitMQ/Keycloak in this VM. This check is
  the place they are proven.
- **Docker:** `warehouse-api` is in `docker-compose.yml` (port 5007,
  database `anaya_warehouse` on the shared `postgres` container).
- **Name collision (builder note):** the entity `Warehouse` collides with
  the namespace `Anaya.Warehouse` — any file under `Anaya.Warehouse.*`
  that uses the bare `Warehouse` type must qualify it as
  `Domain.Warehouse`. The same will recur in future services whose entity
  name matches a namespace segment.

## Slice 7 addendum — scan pick + dispatch manifest (2026-12-19)

Run the appended Slice 7 block in `sql/07_warehouse.sql` once
(`pick_lines.qty_ordered`, `carton_code`). Verify:
`POST /api/picks/{id}/scan` blocks wrong product and foreign-warehouse
location, accumulates continuous scans, records carton, prompts on
short pick. Dispatch with `scannedLines` must match transfer lines
exactly or nothing dispatches (null = legacy unscanned dispatch,
still allowed — reversible policy). Consumer queue
`warehouse.pos-offline-document`: PICK_CONFIRM accumulates lines and
starts the pick; completion/short-pick sign-off stays human.

## Slice 8 addendum — location balances + work (2026-12-20, NOT live-proven)
Run Slice 8 block in `sql/07_warehouse.sql` once. Verify:
putaway completion raises `GET /api/work/location-balances?warehouseId&skuId&storePhysicalQty`
(location total vs store physical variance); pick completion deducts and
short picks appear in `GET /api/work/short-pick-exceptions` (resolve with
recount/reallocate/accept-short); `POST /api/work/generate-putaway`
(GRN lines → draft + suggested locations, duplicate GRN 409) and
`POST /api/work/generate-pick` (order lines → draft pick).
