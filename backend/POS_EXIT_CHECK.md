# POS (5008) — Exit Check

Run this on your machine, from a fresh extraction of `anaya-service-template.zip`.
It proves POS end to end: open the day, sell, take payment, close the day —
plus voids and the offline sync queue with its conflicts.

POS owns **no stock and no pricing**. Inventory (5006) is the source of truth
for stock; Pricing (5003) is the source of truth for prices. POS reads the
price at sale time and the charged price stands even if master prices change
later. A completed sale emits `PosSaleCompleted` with its lines and Inventory
posts the stock out (L1, built 2026-12-19 — proof in
`INVENTORY_EXIT_CHECK.md` §2f). POS also has one consumer of its own since
2026-12-19: `ReturnReceived` marks the original sale RETURNED (§6).

## 0. Prerequisites

- PostgreSQL running. Create the database and run the schema:
  - `createdb anaya_pos`
  - `psql -d anaya_pos -f sql/08_pos.sql` (9 tables, schema `pos`)
  - Existing database created before 2026-12-19? Apply the
    `qty_returned` ALTER in §6 first — the new code maps that column.
- `sql/08_pos.sql` is bundled in this zip (see `sql/README.md`).
- Identity (5001) running with Keycloak, and a platform JWT with
  `pos.read` / `pos.write` — same token flow as `IDENTITY_EXIT_CHECK.md`.
  The OWNER role carries both.
- Start POS: `docker compose up -d pos-api` (port 5008), or run the Api from
  the project folder:
  `dotnet run --project src/Services/Pos/Anaya.Pos.Api -c Release`
  (run it from the Api project folder so appsettings resolve; port 5008).

## 1. Smoke

- `GET /health` → 200. `GET /health/ready` → 503 without a DB, 200 with one.
- `GET /swagger/v1/swagger.json` → 200. Swagger lists **23 `/api` paths,
  29 operations** across 6 controllers.
- Anonymous `GET /api/sales`, `/api/day-sessions`, `/api/voids` → 401 (the
  fallback authenticated-user policy). A token with only `pos.read` calling
  `POST /api/day-sessions` → 403.

## 2. Tests

```bash
cd tests/Anaya.Pos.Tests
dotnet test
```

Expect: **217 tests total — 203 unit, 14 DB-gated** (12 of the unit tests
are the ReturnReceived consumer + MarkReturned/RecordReturn domain rules,
added 2026-12-19). Known pre-existing unit failures, found by harness
2026-12-19 in untouched areas and NOT caused by Slice 2: 8 (close-day
expected-cash assertion, 7 validator property-name assertions) — expect
those to show until they are fixed separately; every Slice 2 test passes.
(env `POS_TEST_CONNECTION`; they skip, not fail, without it).
The DB tests prove the full open → sale → payment → close flow, the void
through real repos, the unique constraints (invoice number, idempotency
key), FK enforcement, the tenant filter, and the inbox exactly-once write
against real Postgres. The Api tests prove the HTTP flows below against a
WebApplicationFactory with auth enforced.

## 3. One day end to end

Get a token first (see §0), then Swagger: http://localhost:5008/swagger —
POST in this order, copying the `id` out of each response. Use a real SKU id
from the Catalog check for `<sku-id>`. Any Guid works for the store and till.

1. Open the day: `POST /api/day-sessions`
   `{"storeId":"<store>","tillId":"<till>","openedBy":"<your-user-id>","openingCash":5000}`
   → 201, `status` OPEN; copy `id` as `<session-id>`.
2. Wrong-state: open a second session on the same till → **400**
   (one OPEN session per till).
3. Sale 1: `POST /api/sales`
   `{"invoiceNumber":"INV-1001","storeId":"<store>","tillId":"<till>","daySessionId":"<session-id>","customerId":null,"offlineCreated":false,"idempotencyKey":"key-1"}`
   → 201, `status` DRAFT; copy `id` as `<sale-id>`.
4. Completing the empty draft: `POST /api/sales/<sale-id>/complete`
   → **400** (needs ≥1 line and payment covering the total).
5. Line: `POST /api/sales/<sale-id>/lines`
   `{"skuId":"<sku-id>","qty":1,"unitPrice":330,"discount":0,"taxRate":0,"batchId":null}`
   → 200. Totals are derived from the lines, never typed: Subtotal =
   Σ qty×price, TaxAmount = round((qty×price − discount) × taxRate/100, 2,
   half away from zero), GrandTotal = Σ line totals.
6. Completing with lines but no payment → **400**.
7. Payment: `POST /api/sales/<sale-id>/payments`
   `{"method":"CASH","amount":400,"reference":null,"status":null}` → 200,
   `status` AUTHORISED. (Overpayment is allowed — the excess is change.)
8. `POST /api/sales/<sale-id>/complete` → 200, `status` COMPLETED,
   `grandTotal` 330.
9. Completing a COMPLETED sale → **400**.
10. Sale 2, UPI: same as step 3 with a new invoice number and
    `idempotencyKey`, one line at ₹100, one payment
    `{"method":"UPI","amount":100}` → complete → 200.
11. Capture the cash payment: `PUT /api/sale-payments/<payment-id>/status`
    `{"status":"CAPTURED"}` → 200. Capturing it again → **400**
    (AUTHORISED → CAPTURED only from AUTHORISED).
12. Close the day: `POST /api/day-sessions/<session-id>/close`
    `{"closingCash":5330}` → 200, `status` CLOSED, `expectedCash` **5330**,
    `variance` **0**. Expected cash is computed by the service, not typed:
    opening 5000 + cash taken on the day's COMPLETED sales, capped per sale
    at its grand total (the ₹400 cash payment counts as ₹330 — the ₹70
    excess is change given back, not cash held). The UPI sale counts for
    nothing at close. VOIDED/RETURNED sales are excluded.
13. Closing a CLOSED session → **400**.
14. `GET /api/sales/<sale-id>/lines` → `total` 1.
    `GET /api/sales/<sale-id>/payments` → `total` 1, `status` CAPTURED.
15. Idempotency: `POST /api/sales` again with the same `idempotencyKey`
    `key-1` → 200 with the original sale. A new sale with the same
    `invoiceNumber` `INV-1001` → **409**.

## 4. Void

1. Open a second day session (new till, or after closing the first), create
   and complete a ₹100 cash sale as in §3 steps 3–8.
2. Self-approval is rejected: `POST /api/sales/<sale-id>/void`
   `{"reasonCode":"CUSTOMER_LEFT","voidedBy":"<you>","approvedBy":"<you>"}`
   → **400** (a person cannot approve their own void).
3. `POST /api/sales/<sale-id>/void`
   `{"reasonCode":"CUSTOMER_LEFT","voidedBy":"<you>","approvedBy":"<someone-else>"}`
   → 200, `status` VOIDED.
4. `GET /api/voids` → `total` 1, `saleId` matches, `approvedBy` matches.
5. Voiding a VOIDED sale → **400**.

## 5. Offline sync queue

1. Enqueue: `POST /api/offline-sync`
   `{"documentType":"SALE","documentId":"<any-guid>","payload":"{\"total\":330}"}`
   → 201, `status` QUEUED; copy `id` as `<entry-id>`.
2. A second QUEUED entry for the same document → **409**.
3. Retrying a QUEUED entry: `POST /api/offline-sync/<entry-id>/retry`
   → **400** (only FAILED/CONFLICT entries retry).
4. Conflict: `POST /api/offline-sync/<entry-id>/mark-conflict`
   `{"localPayload":"{\"total\":330}","serverPayload":"{\"total\":300}"}`
   → 200, `status` CONFLICT. This opens a SyncConflict row.
5. `GET /api/sync-conflicts` → `total` 1, `status` OPEN; copy its `id`.
6. Retrying while the conflict is open → **400**.
7. Resolve: `POST /api/sync-conflicts/<conflict-id>/resolve`
   `{"resolvedBy":"<you>","resolution":"SERVER_WINS"}` → 200,
   `status` RESOLVED. (Server wins for masters; the charged price on a
   bill never changes.)
8. Now the retry is allowed: `POST /api/offline-sync/<entry-id>/retry`
   → 200, `status` QUEUED.
9. `POST /api/offline-sync/<entry-id>/mark-synced` → 200, `status` SYNCED.

## 6. Return marks the sale RETURNED (built 2026-12-19, S-E1.8 — needs Returns + RabbitMQ)

Existing databases first (fresh `sql/08_pos.sql` already has the column):

```sql
ALTER TABLE pos.sale_lines
  ADD COLUMN qty_returned numeric(18,4) NOT NULL DEFAULT 0
  CHECK (qty_returned >= 0 AND qty_returned <= qty);
```

With POS, Returns (5010) and RabbitMQ up, and a COMPLETED sale of qty 10
for one SKU (§3 shape, line qty 10):

1. **Return received → sale RETURNED, line qty tracked.** Create a return
   in Returns against that sale (`sourceType` `POS_SALE`, `sourceId` = the
   sale id, line qtyReturned 4 — RETURNS_EXIT_CHECK §7 shape). Expect in
   POS: `GET /api/sales/<sale-id>` → `status` RETURNED;
   `GET /api/sales/<sale-id>/lines` → `qtyReturned` 4. In the database:
   `pos.inbox_events` holds `ReturnReceived:<return-id>` PROCESSED once.
   Restart POS (or republish): nothing changes again — redelivery is a
   no-op, qtyReturned stays 4.
2. **Second partial return accumulates.** Another return of 6 against the
   same sale → `qtyReturned` 10, status stays RETURNED.
3. **Over-return is blocked, visibly.** A third return of 1 against the
   same sale must NOT move POS: `qtyReturned` stays 10 and the
   `pos.return-received` queue requeues with a log warning naming the
   return (Returns itself does not check against the source sale, so this
   consumer cap is the backstop — the disagreement stays visible until a
   person resolves it; there is no DLQ yet, S-E12.1, so stop POS or purge
   that one message after noting it, or it hot-loops).
4. **Order returns are not POS's.** A return with `sourceType` `ORDER`
   acks as a no-op in POS (inbox row only, no sale touched).
5. **Voided sale return fails.** A return against a VOIDED sale requeues
   with a warning and the sale stays VOIDED — same hot-loop note as 3.

## 7. Notes and limits

- **Sale rules:** a sale belongs to an OPEN day session (404 if the session
  is missing, 400 if closed). Completion requires ≥1 line and
  AUTHORISED/CAPTURED payments covering the grand total. Lines are never
  edited — removed and re-added. A voided sale cannot be voided again
  (COMPLETED only). `RETURNED` is set only by the ReturnReceived consumer
  (§6): COMPLETED → RETURNED, further partial returns stay RETURNED,
  DRAFT/VOIDED sales reject the return leg (nack/requeue).
- **One consumer:** `ReturnReceived` on queue `pos.return-received`
  (routing key = event name, tenant override from the event,
  inbox-idempotent, handler owns the transaction). POS otherwise only
  publishes. Known limit, same as every consumer today: a
  permanently-failing event (over-return, voided/unknown sale) nacks and
  requeues in a hot loop — no DLQ/backoff until S-E12.1. Stale
  pre-2026-12-19 Returns outbox payloads are not a POS problem (the
  fields POS reads — SourceType/SourceId/Lines — did not change shape),
  but drain them anyway for Inventory's legs (§2g there).
- **Inventory consumer for `PosSaleCompleted` — BUILT 2026-12-19 (L1/L2):**
  Inventory now posts a completed sale out of stock directly per line
  (POS creates no reservation) and posts a void back in, inbox-idempotent
  per SaleId. Proof steps live in `INVENTORY_EXIT_CHECK.md` §2f items
  1–2 (sale → physical down + ledger OUT POS/sale id; void → back in;
  redelivery no-op). This check's §3 still proves the sale itself; §2f
  proves the stock movement. A sale exceeding available (unreserved)
  stock fails the leg and requeues — the till and ledger must not
  silently disagree.
- **Tests:** 217 total (203 unit + 14 DB-gated, env `POS_TEST_CONNECTION`);
  8 pre-existing unit failures in untouched areas (see §2).
  `dotnet test` cannot run in this VM (the sandbox redirects .NET localhost
  TCP, so vstest's testhost never connects) — run it on your machine. The
  14 DB-gated tests skip, not fail, without the connection string.
- **Not verified here:** DB-backed behaviour, authenticated calls, and
  outbox publish — no Postgres/RabbitMQ/Keycloak in this VM. This check is
  the place they are proven.
- **Docker:** `pos-api` is in `docker-compose.yml` (port 5008, database
  `anaya_pos` on the shared `postgres` container).
- **Name collision (builder note):** the entity `Void` collides with
  `System.Void` — qualify it as `Domain.Void` outside the Domain project.
  Same lesson as Warehouse's `Warehouse`/`Anaya.Warehouse` collision:
  an entity name matching a namespace segment or a framework type needs
  qualification wherever it is used.
