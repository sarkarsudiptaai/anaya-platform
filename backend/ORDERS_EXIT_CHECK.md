# Orders (5009) — Exit Check

Run this on your machine, from a fresh extraction of `anaya-service-template.zip`.
It proves Orders end to end: channels, B2B customers with the credit gate,
orders, fulfilments and deliveries — including the blocked-customer case
(B2B-7001) and the cancel-releases-credit case.

Orders owns **no stock and no pricing**. Inventory (5006) is the source of
truth for stock; Pricing (5003) for prices. A confirmed order emits
`OrderConfirmed` with its lines, so Inventory can reserve the stock — the
Inventory consumer for that event is a later integration step (see §6), not
part of this check. The credit reserve below is against the customer's
credit limit, not against stock.

## 0. Prerequisites

- PostgreSQL running. Create the database and run the schema:
  - `createdb anaya_orders`
  - `psql -d anaya_orders -f sql/09_orders.sql` (10 tables, schema `orders`)
- `sql/09_orders.sql` is bundled in this zip (see `sql/README.md`).
- Identity (5001) running with Keycloak, and a platform JWT with
  `orders.read` / `orders.write` — same token flow as
  `IDENTITY_EXIT_CHECK.md`. The OWNER role carries both.
- Start Orders: `docker compose up -d orders-api` (port 5009), or run the
  Api from the project folder:
  `dotnet run --project src/Services/Orders/Anaya.Orders.Api -c Release`
  (run it from the Api project folder so appsettings resolve; port 5009).

## 1. Smoke

- `GET /health` → 200. `GET /health/ready` → 503 without a DB, 200 with one.
- `GET /swagger/v1/swagger.json` → 200. Swagger lists **34 `/api` paths,
  46 operations** across 6 controllers.
- Anonymous `GET /api/orders`, `/api/channels`, `/api/fulfilments` → 401
  (the fallback authenticated-user policy). A token with only `orders.read`
  calling `POST /api/orders` → 403.

## 2. Tests

```bash
cd tests/Anaya.Orders.Tests
dotnet test
```

Expect: **279 tests total — 263 unit pass, 16 DB-gated**
(env `ORDERS_TEST_CONNECTION`; they skip, not fail, without it).
The DB tests prove the full channel → customer → order → check → confirm →
allocate → fulfil → dispatch → deliver → close flow, the unique constraints
(channel code, order number, idempotency key), FK enforcement, the tenant
filter, and the inbox exactly-once write against real Postgres. The Api
tests prove the HTTP flows below against a WebApplicationFactory with auth
enforced.

## 3. One B2B order end to end

Get a token first (see §0), then Swagger: http://localhost:5009/swagger —
POST in this order, copying the `id` out of each response. Use a real SKU id
from the Catalog check for `<sku-id>`. Any Guid works for the store.

1. Channel: `POST /api/channels`
   `{"code":"B2B","name":"Wholesale"}` → 201; copy `id` as `<channel-id>`.
2. Duplicate channel code → **409**.
3. B2B customer: `POST /api/b2b-customers`
   `{"code":"ACME","legalName":"Acme Traders","gstin":null,"creditLimit":100000,"paymentTerms":"NET30"}`
   → 201, `status` ACTIVE, `creditUsed` 0; copy `id` as `<customer-id>`.
4. Order: `POST /api/orders`
   `{"orderNumber":"ORD-5001","channelId":"<channel-id>","b2bCustomerId":"<customer-id>","customerId":null,"storeId":"<store>","orderDate":"2026-12-04","idempotencyKey":"key-1"}`
   → 201, `status` DRAFT, `totalAmount` 0; copy `id` as `<order-id>`.
5. Confirming with no credit check: `POST /api/orders/<order-id>/confirm`
   → **400**.
6. Line: `POST /api/orders/<order-id>/lines`
   `{"skuId":"<sku-id>","qtyOrdered":2,"unitPrice":100}` → 200,
   `lineTotal` 200. `GET /api/orders/<order-id>` → `totalAmount` 200.
   (Totals are re-derived from the lines, never typed.)
7. Credit check: `POST /api/credit-checks`
   `{"orderId":"<order-id>","requestedAmount":null}` → 201,
   `result` APPROVED, `requestedAmount` 200 (null defaults to the order
   total). Approval rule: customer ACTIVE and
   CreditUsed + Requested ≤ CreditLimit.
8. Confirm: `POST /api/orders/<order-id>/confirm` → 200, `status`
   CONFIRMED. `GET /api/b2b-customers/<customer-id>` → `creditUsed` **200**
   (the total is reserved against the customer's credit).
9. Confirming again → **400**.
10. Allocate: `POST /api/orders/<order-id>/allocate` → 200, `status`
    ALLOCATED. `GET /api/orders/<order-id>/lines` → `qtyAllocated` 2.
11. Fulfilment: `POST /api/fulfilments`
    `{"orderId":"<order-id>","warehouseId":null}` → 201, `status` DRAFT;
    copy `id` as `<fulfilment-id>`.
12. Line: `POST /api/fulfilments/<fulfilment-id>/lines`
    `{"orderLineId":"<line-id>","qty":2}` → 200.
13. `POST /api/fulfilments/<fulfilment-id>/picked` → 200, `status` PICKED.
    `POST /api/fulfilments/<fulfilment-id>/packed` → 200.
14. Dispatch: `POST /api/fulfilments/<fulfilment-id>/dispatch` → 200,
    `status` DISPATCHED, `shippedAt` set. Dispatch is the only point
    `qtyFulfilled` moves: `GET /api/orders/<order-id>/lines` →
    `qtyFulfilled` 2. Over-fulfilment is guarded across all non-cancelled
    fulfilments (fulfilled + Σ qty ≤ ordered).
15. The order itself moves: `POST /api/orders/<order-id>/picked` → 200.
    `POST /api/orders/<order-id>/packed` → 200.
    `POST /api/orders/<order-id>/dispatched` → 200.
16. Delivery (creation requires a DISPATCHED fulfilment):
    `POST /api/deliveries`
    `{"fulfilmentId":"<fulfilment-id>","courier":"Delhivery","trackingNumber":"TRK-1"}`
    → 201, `status` CREATED; copy `id` as `<delivery-id>`.
17. `POST /api/deliveries/<delivery-id>/in-transit` → 200, `status`
    IN_TRANSIT.
    `POST /api/deliveries/<delivery-id>/delivered` → 200, `status`
    DELIVERED, `deliveredAt` set. The delivery completing marks the
    fulfilment DELIVERED too: `GET /api/fulfilments/<fulfilment-id>` →
    `status` DELIVERED.
18. `POST /api/orders/<order-id>/delivered` → 200.
    `POST /api/orders/<order-id>/close` → 200, `status` CLOSED.
19. Closing a CLOSED order → **400**.

## 4. Blocked customer, cancel, idempotency

1. **Blocked (the B2B-7001 shape):** create a second customer with
   `creditLimit` 100, then an order for it with one line totalling 200.
   `POST /api/credit-checks` → 201, `result` **BLOCKED**.
   `POST /api/orders/<order-id>/confirm` → **400** — the order cannot
   confirm. (Blocking the customer directly,
   `POST /api/b2b-customers/<id>/block`, has the same effect on the next
   check.)
2. **Cancel releases credit:** on a fresh confirmed order (creditUsed 200),
   `POST /api/orders/<order-id>/cancel` → 200, `status` CANCELLED.
   `GET /api/b2b-customers/<customer-id>` → `creditUsed` **0**.
   (Cancel is allowed only from DRAFT/CONFIRMED/ALLOCATED.)
3. **Idempotency:** `POST /api/orders` again with the same
   `idempotencyKey` `key-1` → 200 with the original order. A new order with
   the same `orderNumber` `ORD-5001` → **409**.

## 5. Verify in the database (the proof)

```sql
-- the order and its credit
SELECT order_number, status, total_amount FROM orders.orders;
SELECT code, status, credit_limit, credit_used FROM orders.b2b_customers;
SELECT order_id, result, requested_amount FROM orders.credit_checks;
SELECT qty_ordered, qty_allocated, qty_fulfilled FROM orders.order_lines;
SELECT status FROM orders.fulfilments;
SELECT status, courier, tracking_number FROM orders.deliveries;
-- the outbox events were written in the same transactions, then published
SELECT event_type, aggregate_id, status, published_at FROM orders.outbox_events
 ORDER BY occurred_at DESC;
```

Expect: one CLOSED order (total 200), one customer with creditUsed 200
(the reserve stays after close — only cancelling releases it, §4 step 2;
invoice settlement against the reserve belongs to Finance, not this
service), one APPROVED check, one DELIVERED fulfilment and delivery. Outbox shows `ChannelCreated`,
`B2bCustomerCreated`, `OrderCreditChecked`, `OrderConfirmed`,
`OrderFulfilmentDispatched`, `OrderDelivered` — each with the real
aggregate id. `status = PUBLISHED` within ~5 seconds if RabbitMQ is up
(the relay polls every 5s); `PENDING` if no broker is running. The
`inbox_events` table exists but stays empty: Orders publishes only and
consumes nothing.

## 6. Notes and limits

- **Order lifecycle:** DRAFT → CONFIRMED → ALLOCATED → PICKED → PACKED →
  DISPATCHED → DELIVERED → CLOSED; CANCELLED only from
  DRAFT/CONFIRMED/ALLOCATED. No delete for orders.
- **Credit gate:** B2B confirmation requires the customer ACTIVE and the
  latest credit check for the order APPROVED (missing check or BLOCKED →
  400). Confirm reserves `TotalAmount` against the customer's credit;
  cancelling a CONFIRMED/ALLOCATED order releases it. The latest check
  wins, both ways.
- **Fulfilment:** DRAFT → PICKED → PACKED → DISPATCHED → DELIVERED,
  CANCELLED from DRAFT/PICKED/PACKED. Delivery CREATED → IN_TRANSIT →
  DELIVERED, FAILED from CREATED/IN_TRANSIT; creation requires a
  DISPATCHED fulfilment; delivery completion also marks the fulfilment
  DELIVERED and emits `OrderDelivered`.
- **No consumers, by design:** the credit gate runs as a command before
  stock is reserved, and fulfilment/delivery are driven through this API,
  not by inbound events. `IInboxStore` exists anyway for the first
  consumer.
- **Inventory consumers for Orders events — BUILT 2026-12-19 (L3/L4/L5):**
  confirm reserves B2B stock in Inventory, cancel releases it, dispatch
  consumes it (partially on a split fulfilment). Two contract changes
  came with it: confirm now REFUSES an order with no storeId (400
  "fulfilling store required" — set the fulfilling store on the draft;
  `OrderConfirmed.StoreId` is non-nullable), and `OrderCancelled`
  carries `WasConfirmed` so a draft cancel is a no-op in Inventory while
  a confirmed cancel must find its reservation. Proof steps:
  `INVENTORY_EXIT_CHECK.md` §2f items 3–6. Drain/discard pre-2026-12-19
  OrderConfirmed/OrderCancelled outbox rows before first run (old
  payloads read as no-store / draft-cancel).
- **Tests:** 279 total (263 unit + 16 DB-gated, env
  `ORDERS_TEST_CONNECTION`). `dotnet test` cannot run in this VM (the
  sandbox redirects .NET localhost TCP, so vstest's testhost never
  connects) — run it on your machine. The 16 DB-gated tests skip, not
  fail, without the connection string.
- **Not verified here:** DB-backed behaviour, authenticated calls, and
  outbox publish — no Postgres/RabbitMQ/Keycloak in this VM. This check is
  the place they are proven.
- **Docker:** `orders-api` is in `docker-compose.yml` (port 5009, database
  `anaya_orders` on the shared `postgres` container).

## 7. Slice 9 — billing + delivery + POD + settlement (2026-12-20)

Prerequisites: run the Slice 9 block at the end of `sql/09_orders.sql`
once on existing DBs (idempotent). Permission catalog 66 → 70
(`orders.billing.write`, `orders.delivery.write`,
`orders.settlement.write`, `orders.settlement.approve`) — re-seed
Identity permissions and re-login; legacy `orders.write` implies
billing/delivery writes only, never settlement approval.

1. Setup: `POST /api/delivery-setup/serviceable-areas`
   `{"pincode":"700001","storeId":"<store>","areaName":"Central"}`;
   `POST /api/delivery-setup/slots` (capacity 5);
   `POST /api/delivery-setup/charge-rules`
   `{"code":"STD","flatCharge":40,"freeAboveAmount":499,"codFee":10,"perKmCharge":0,"slotSurcharge":0}`.
2. Home order: create order + line with tax snapshot
   (`{"skuId":"<sku>","qtyOrdered":2,"unitPrice":66,"taxRatePercent":5,"hsnCode":"0401"}`),
   then `POST /api/orders/<id>/delivery-details` HOME_DELIVERY/COD with
   address, pincode 700001, slot and charge rule → `deliveryCharge` 40,
   `codFee` 10, total 182. Unserviceable pincode → 400. Confirm books
   the slot (`bookedCount` +1).
3. Allocate (or `allocate-partial` for a backorder + promise date),
   fulfilment → pick (`record-pick` with a short line + reason) → pack
   (`record-pack` cartons/weight) → dispatch → `dispatch-document`
   (challan/manifest derived, `ewayStatus` NOT_CONFIGURED).
4. Invoice: `POST /api/orders/<id>/invoice` → `ORD-INV/<FY>/000001`,
   GST breakup derived; a line without `taxRatePercent` → 400 (no
   silent 0%). Second invoice → 409.
5. Delivery: create (COD collection opens DUE 182), `assign-rider`,
   `out-for-delivery` (attempt 1), `pod-otp` (code returned once, only
   hash stored), `delivered` with `{"recipientName":"…","otp":"…"}` →
   DELIVERED, order DELIVERED. Delivered without POD evidence → 400.
   Partial: `delivered` with `lines` (1 delivered / 1 refused) →
   PARTIALLY_DELIVERED, invoice refund recorded, refused goods post
   IN + quarantine in Inventory (check ledger/balance: physical +1,
   quarantine +1, available unchanged).
6. Failure/RTO: `failed` with reason + next attempt → `out-for-delivery`
   again (attempt 2) → `failed` → `rto` → `rto-received` → Inventory
   physical/quarantine up, available unchanged.
7. COD/settlement: `POST /api/deliveries/<id>/cod-collection`
   `{"amount":182,"method":"CASH"}` → COLLECTED. Close before invoice
   or before COD collection → 400. `POST /api/settlements` naming the
   collection with remitted 150 → SHORTAGE 32; approve as the same user
   → 400 (maker-checker), approve as another user with
   `orders.settlement.approve` → APPROVED.
8. Pickup/tracking/import: `POST /api/pickups` EXCHANGE without
   deliveryId → 400, with it → SCHEDULED → `picked-up`;
   `GET /api/orders/<id>/tracking`; `POST /api/channel-imports` twice
   with same external id → same import (replay), mapping-required row
   stays in the queue.
9. DB proof: `order_invoices`, `delivery_lines`, `cod_collections`,
   `courier_settlements`, `notification_logs` (SKIPPED_NOT_CONFIGURED
   until a provider is configured), outbox `OrderInvoiceIssued`,
   `OrderDeliveryPartiallyDelivered`, `OrderDeliveryRtoReceived`,
   `OrderCodCollected`, `CourierSettlementApproved`.
