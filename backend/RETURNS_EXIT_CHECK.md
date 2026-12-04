# Returns (5010) — Exit Check

Run this on your machine, from a fresh extraction of `anaya-service-template.zip`.
It proves Returns end to end: receive a return, inspect it, and take exactly
one outcome — restock, refund, exchange or disposal — then close it.

A return moves **no stock itself**. Inventory (5006) posts stock back when it
receives the return events, and POS (5008) marks the original sale RETURNED
when it receives `ReturnReceived` — both are later integration steps (see §6),
not part of this check. This service only records the return and its outcome.

## 0. Prerequisites

- PostgreSQL running. Create the database and run the schema:
  - `createdb anaya_returns`
  - `psql -d anaya_returns -f sql/10_returns.sql` (7 tables, schema `returns`)
- `sql/10_returns.sql` is bundled in this zip (see `sql/README.md`).
- Identity (5001) running with Keycloak, and a platform JWT with
  `returns.read` / `returns.write` — same token flow as
  `IDENTITY_EXIT_CHECK.md`. The OWNER role carries both.
- Start Returns: `docker compose up -d returns-api` (port 5010), or run the
  Api from the project folder:
  `dotnet run --project src/Services/Returns/Anaya.Returns.Api -c Release`
  (run it from the Api project folder so appsettings resolve; port 5010).

## 1. Smoke

- `GET /health` → 200. `GET /health/ready` → 503 without a DB, 200 with one.
- `GET /swagger/v1/swagger.json` → 200. Swagger lists **17 `/api` paths,
  23 operations** across 4 controllers.
- Anonymous `GET /api/returns` and `GET /api/returns/{id}/inspections` →
  401 (the fallback authenticated-user policy). A token with only
  `returns.read` calling `POST /api/returns` → 403.

## 2. Tests

```bash
cd tests/Anaya.Returns.Tests
dotnet test
```

Expect: **196 tests total — 180 unit pass, 16 DB-gated**
(env `RETURNS_TEST_CONNECTION`; they skip, not fail, without it).
The DB tests prove the full create → inspect → restock/refund/exchange/
dispose flows, the unique constraints (return number, idempotency key), FK
enforcement, the tenant filter, and the inbox exactly-once write against
real Postgres. The Api tests prove the HTTP flows below against a
WebApplicationFactory with auth enforced.

## 3. One return end to end (restock)

Get a token first (see §0), then Swagger: http://localhost:5010/swagger —
POST in this order, copying the `id` out of each response. Use a real sale
id from the POS check for `<sale-id>` and a real SKU id from the Catalog
check for `<sku-id>`.

1. Create the return — the goods are physically in the store at receipt,
   so the lines are created with the return in one call:
   `POST /api/returns`
   `{"returnNumber":"RET-1001","sourceType":"POS_SALE","sourceId":"<sale-id>","storeId":null,"customerId":null,"reasonCode":"DAMAGED","returnDate":"2026-12-04","idempotencyKey":"key-1","lines":[{"skuId":"<sku-id>","qtyReturned":2,"condition":"GOOD"}]}`
   → 201, `status` RECEIVED; copy `id` as `<return-id>`.
2. `POST /api/returns/<return-id>/start-inspection` → 200, `status`
   UNDER_INSPECTION.
3. Inspection: `POST /api/returns/<return-id>/inspections`
   `{"inspector":"<your-user-id>","result":"RESTOCK","remarks":"Saleable"}`
   → 201, `result` RESTOCK.
4. `GET /api/returns/<return-id>/lines` → `total` 1; copy the line `id`.
5. Account for the line: `PUT /api/returns/<return-id>/lines/<line-id>`
   `{"condition":"DAMAGED","qtyRestocked":1,"qtyDisposed":1}` → 200.
   (Every line must be fully accounted before an outcome:
   restocked + disposed = returned.)
6. `POST /api/returns/<return-id>/mark-restocked` → 200, `status`
   RESTOCKED. A partly-restocked/partly-disposed return closes as
   RESTOCKED, with the disposed quantities carried in the
   `ReturnRestocked` event lines so Inventory can write them off from the
   same event.
7. `POST /api/returns/<return-id>/close` → 200, `status` CLOSED.
8. Closing a CLOSED return → **400**.
9. A return takes exactly one outcome: once RESTOCKED it cannot also be
   refunded, exchanged or disposed.

## 4. Refund, exchange, disposal

Each flow starts from a fresh return (steps 1–3 of §3, inspection result
RESTOCK unless noted).

**Refund** — approval is this service's fraud control (PENDING → APPROVED →
PROCESSED):

1. `POST /api/returns/<return-id>/refunds`
   `{"amount":100,"method":"UPI","returnedValue":330}` → 201, `status`
   PENDING; copy `id` as `<refund-id>`.
2. Processing before approval: `POST /api/returns/<return-id>/refunds/<refund-id>/process`
   → **400**.
3. `POST /api/returns/<return-id>/refunds/<refund-id>/approve` → 200,
   `status` APPROVED.
4. `POST /api/returns/<return-id>/refunds/<refund-id>/process` → 200,
   `status` PROCESSED, `processedAt` set.
5. `GET /api/returns/<return-id>` → `status` **REFUNDED**.

**Exchange:**

1. `POST /api/returns/<return-id>/exchanges`
   `{"newSkuId":"<sku-id>","qty":1,"priceDifference":50}` → 201.
   (A negative price difference is allowed — the customer owes less.)
2. `GET /api/returns/<return-id>` → `status` **EXCHANGED**.

**Disposal** — inspection result DISPOSE instead of RESTOCK:

1. `PUT /api/returns/<return-id>/lines/<line-id>`
   `{"condition":"DAMAGED","qtyRestocked":0,"qtyDisposed":2}` → 200.
2. `POST /api/returns/<return-id>/mark-disposed` → 200, `status`
   DISPOSED.

## 5. Refund cap, idempotency, verify in the database

**Refund cap:** return lines carry no price (the DDL has none), so the cap
is enforced against the returned value the caller declares per refund —
`amount` ≤ `returnedValue`, checked in the validator and the handler,
cumulatively across all non-FAILED refunds on the return. A FAILED refund
frees its amount and frees the return to take another outcome. A refund
above the cap → **400**. (Design note: if you would rather have the cap
stored on the return or read from the source sale, that needs a DDL change
or a cross-service read — see §6.)

**Idempotency:** `POST /api/returns` again with the same `idempotencyKey`
`key-1` → **200** with the original return. A new return with the same
`returnNumber` `RET-1001` → **409**. (200, not 201 — see the fix note in
§6.)

```sql
-- the return and its outcome
SELECT return_number, status, source_type FROM returns.returns;
SELECT qty_returned, qty_restocked, qty_disposed, condition FROM returns.return_lines;
SELECT result, inspector FROM returns.inspections;
SELECT amount, method, status FROM returns.refunds;
-- the outbox events were written in the same transactions, then published
SELECT event_type, aggregate_id, status, published_at FROM returns.outbox_events
 ORDER BY occurred_at DESC;
```

Expect: one CLOSED/RESTOCKED (or REFUNDED/EXCHANGED/DISPOSED) return, its
lines fully accounted, the inspection recorded. Outbox shows
`ReturnReceived`, `ReturnInspected`, and the outcome event
(`ReturnRestocked` / `ReturnRefunded` / `ReturnExchanged` /
`ReturnDisposed`) — each with the real aggregate id. `status = PUBLISHED`
within ~5 seconds if RabbitMQ is up (the relay polls every 5s); `PENDING`
if no broker is running. The `inbox_events` table exists but stays empty:
Returns publishes only and consumes nothing.

## 6. Notes and limits

- **Lifecycle (single outcome, one status column):** RECEIVED →
  UNDER_INSPECTION → exactly one of RESTOCKED / EXCHANGED / REFUNDED /
  DISPOSED → CLOSED. No restock without inspection: MarkRestocked needs a
  RESTOCK inspection + every line fully accounted + something actually
  restocked; MarkDisposed needs a DISPOSE inspection + all lines accounted
  + nothing restocked. A return with a PENDING/APPROVED refund outstanding
  cannot take the restock, dispose or exchange outcome. A refund/exchange
  is created only while UNDER_INSPECTION with ≥1 inspection recorded.
  REFURBISH is recorded but does not move the return — the goods come back
  and are inspected again.
- **Lines:** created with the return (a receipt document — the goods are
  in the store at creation). Add/Remove only while RECEIVED (removing the
  last line is rejected); quantities/condition only via UpdateReturnLine
  while UNDER_INSPECTION, guarded restocked + disposed ≤ returned.
- **No deletes anywhere:** returns, refunds, exchanges and inspections are
  financial/audit documents. ReturnNumber + IdempotencyKey unique, replay
  returns the original, 23505 race fallback → 409.
- **No consumers, by design:** a return is started by an operator through
  this API, referencing the source sale/order by plain uuid — it needs no
  event to exist. `IInboxStore` exists anyway for the first consumer.
- **Follow-up — integration pass, Returns legs:** the Returns events now
  exist, so the pass in `INVENTORY_INTEGRATION_PASS_SPEC.md` can be
  extended: Inventory quarantines on `ReturnReceived`, posts stock back on
  `ReturnRestocked`, writes off on `ReturnDisposed`, posts the replacement
  out on `ReturnExchanged`; POS marks the original sale RETURNED on
  `ReturnReceived`; Finance settles on `ReturnRefunded`. Owed with the
  other consumer legs, after the services land.
- **Fix applied 2026-12-04 — idempotent replay now returns 200, not 201
  (cross-service):** the Returns Tests agent found that every create
  controller returned `CreatedAtAction` (201) unconditionally, so a replay
  returned 201 while the POS/Orders Api tests asserted 200 — those
  assertions would have failed on your machine. Fixed at the kernel:
  `Result<T>` gained `IsReplay` + `SuccessReplay`; the 7 idempotent
  creates (POS sale, Orders order, Returns return, Procurement PO + GRN,
  Production work order, Warehouse stock transfer) return
  `SuccessReplay` on the replay path and their controllers return `Ok`
  (200) for a replay, 201 for a fresh create. Inventory's transfer
  already returned 200 via `ToActionResult` and needed no change. The
  convention is recorded in `SERVICE_BLUEPRINT.md`. All 14 affected
  projects build 0 warnings 0 errors; whole solution 0 errors. The
  POS/Orders exit checks' replay claims (200) are now true, not just
  written. The Returns Api test was updated to assert 200.
- **Design decision to confirm (refund cap):** since return lines carry no
  price, the cap is enforced against a caller-declared `ReturnedValue` per
  refund (cumulative). If you would rather store the value on the return
  or read it from the source sale, say so — that is a DDL change or a
  cross-service read, not a config tweak.
- **Tests:** 196 total (180 unit + 16 DB-gated, env
  `RETURNS_TEST_CONNECTION`). `dotnet test` cannot run in this VM (the
  sandbox redirects .NET localhost TCP, so vstest's testhost never
  connects) — run it on your machine. The 16 DB-gated tests skip, not
  fail, without the connection string.
- **Not verified here:** DB-backed behaviour, authenticated calls, and
  outbox publish — no Postgres/RabbitMQ/Keycloak in this VM. This check is
  the place they are proven.
- **Docker:** `returns-api` is in `docker-compose.yml` (port 5010, database
  `anaya_returns` on the shared `postgres` container).
