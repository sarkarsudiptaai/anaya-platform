# Returns (5010) — Exit Check

Run this on your machine, from a fresh extraction of `anaya-service-template.zip`.
It proves Returns end to end: receive a return, inspect it, and take exactly
one outcome — restock, refund, exchange or disposal — then close it.

A return moves **no stock itself**. Inventory (5006) reacts to the return
events (integration legs L6–L10, built 2026-12-19 — proven in
INVENTORY_EXIT_CHECK §2g, which needs this service running), and POS (5008)
marks the original sale RETURNED when it receives `ReturnReceived` — that
consumer is still a later step (see §6). This service records the return
and its outcome; §7 below is the Returns-side proof for the 2026-12-19
changes (store required at receipt, stored refund cap, fully-accounted
exchange/refund).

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

Expect: **203 tests total — 187 unit pass, 16 DB-gated**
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
   `{"returnNumber":"RET-1001","sourceType":"POS_SALE","sourceId":"<sale-id>","storeId":"<store-id>","customerId":null,"reasonCode":"DAMAGED","returnDate":"2026-12-04","idempotencyKey":"key-1","lines":[{"skuId":"<sku-id>","qtyReturned":2,"condition":"GOOD","returnedValue":660}]}`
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
PROCESSED). Account every line fully first (step 5 of §3): processing a
refund on unaccounted lines returns **400** since 2026-12-19, so the
returned goods cannot strand in quarantine.

1. `POST /api/returns/<return-id>/refunds`
   `{"amount":100,"method":"UPI"}` → 201, `status`
   PENDING; copy `id` as `<refund-id>`. (No `returnedValue` in the
   request any more — the cap is the snapshot stored on the lines, §5.)
2. Processing before approval: `POST /api/returns/<return-id>/refunds/<refund-id>/process`
   → **400**.
3. `POST /api/returns/<return-id>/refunds/<refund-id>/approve` → 200,
   `status` APPROVED.
4. `POST /api/returns/<return-id>/refunds/<refund-id>/process` → 200,
   `status` PROCESSED, `processedAt` set.
5. `GET /api/returns/<return-id>` → `status` **REFUNDED**.

**Exchange:** account every line fully first (step 5 of §3) — exchanging
on unaccounted lines returns **400** since 2026-12-19.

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

**Refund cap (stored snapshot, D-A9, 2026-12-19):** each line's
`returnedValue` (line total from the source sale/order) is stored at
receipt in `return_lines.returned_value`; the cap is the sum over the
return's lines, enforced in the handler cumulatively across all
non-FAILED refunds. The caller-declared per-refund value is retired — a
stale client still sending `returnedValue` on the refund request is
ignored, the stored cap wins. A FAILED refund frees its amount and frees
the return to take another outcome. A refund above the cap → **400**; a
return whose lines carry no stored value (total 0) cannot be refunded.

On a returns database created before 2026-12-19, add the column first
(fresh installs from `sql/10_returns.sql` already have it):

```sql
ALTER TABLE returns.return_lines
  ADD COLUMN IF NOT EXISTS returned_value numeric(18,2) NOT NULL DEFAULT 0
  CHECK (returned_value >= 0);
```

Also drain or discard pre-2026-12-19 outbox rows before starting
Inventory's L6–L10 consumers: old payloads have a nullable StoreId and
no lines on `ReturnExchanged`/`ReturnRefunded`, so those legs fail and
requeue on them (INVENTORY_EXIT_CHECK §2g).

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
- **Integration pass, Returns legs L6–L10 — built 2026-12-19:**
  Inventory posts in + quarantines on `ReturnReceived`, releases/disposes
  on `ReturnRestocked`/`ReturnDisposed`, dispositions + posts the
  replacement out on `ReturnExchanged`, dispositions on
  `ReturnRefunded` (money is Finance's, still waiting on the Phase 6 GL
  freeze). Live proof: INVENTORY_EXIT_CHECK §2g. POS marking the original
  sale RETURNED on `ReturnReceived` is still owed (POS has no consumer
  yet).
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
- **Refund cap decision — taken (D-A9, 2026-12-19):** the stored
  `ReturnedValue` snapshot on the lines replaced the caller-declared
  value; see §5. The snapshot is supplied at receipt from the source
  sale/order — reading it cross-service at receipt time remains a later
  option, not built.
- **Store required at receipt (2026-12-19):** creating a return without
  `storeId` (or with an empty one) returns 400. The column stays
  nullable for pre-rule rows; taking an outcome on a legacy store-less
  return is refused, because its event could not name the store.
- **Tests:** 203 total (187 unit + 16 DB-gated, env
  `RETURNS_TEST_CONNECTION`). `dotnet test` cannot run in this VM (the
  sandbox redirects .NET localhost TCP, so vstest's testhost never
  connects) — run it on your machine. The 16 DB-gated tests skip, not
  fail, without the connection string.
- **Not verified here:** DB-backed behaviour, authenticated calls, and
  outbox publish — no Postgres/RabbitMQ/Keycloak in this VM. This check is
  the place they are proven.
- **Docker:** `returns-api` is in `docker-compose.yml` (port 5010, database
  `anaya_returns` on the shared `postgres` container).

## 7. Slice 2 part A proof (2026-12-19 changes, Returns side)

With the §5 ALTER applied (or a fresh schema) and Returns running:

1. **Store required:** `POST /api/returns` with `"storeId":null` (and
   again with it omitted) → **400**, no row created. With a real
   `<store-id>` → 201 as in §3.
2. **Stored cap:** create a return whose lines total `returnedValue`
   330, inspect it, then `POST .../refunds` `{"amount":331,"method":"CASH"}`
   → **400**; repeat with a stale `"returnedValue":9999` field added →
   still **400** (ignored). `{"amount":100,...}` → 201; a further 250 →
   **400** (cumulative); fail the first refund and the 250 fits.
3. **Fully-accounted guard:** on a fresh inspected return with lines
   NOT yet accounted, `POST .../exchanges` → **400** and processing an
   approved refund → **400** (refund stays APPROVED, return stays
   UNDER_INSPECTION). Account the lines (§3 step 5) and both succeed;
   the `ReturnExchanged`/`ReturnRefunded` outbox payloads now carry
   `storeId` (non-null) and the final `lines`.
4. **Database:** `SELECT qty_returned, returned_value FROM
   returns.return_lines;` shows the snapshot stored at receipt, and the
   outbox payloads in §5's query carry `storeId` + `lines` on every
   outcome event.

## Slice 14 addendum — offline RETURN consumer (2026-12-20, NOT live-proven)

Offline RETURN (capped, source sale id as reference, scanned
skuId:qty lines) ingested by POS → Returns creates RECEIVED return
`RET-OFF-…` + lines (ReturnedValue = capped total by qty, tax split
unknown = 0) and emits ReturnReceived → Inventory quarantine + POS sale
RETURNED. Missing sale id/lines: POS ingestion rejects
RETURN_INCOMPLETE (stays on device); a malformed event reaching Returns
fails to retry/DLQ (`returns.pos-offline-return.dlq`), never guessed.
Redelivery is a no-op (inbox + idempotency key).
