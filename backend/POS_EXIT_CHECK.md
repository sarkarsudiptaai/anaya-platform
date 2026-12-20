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

## 8. Slice 3 — POS integrity (built 2026-12-19; S-E2.1/2.2/2.11/2.12, S-E5.1/5.2)

Actor and approver identity now come from JWT claims only. Request bodies
no longer carry `openedBy` / `voidedBy` / `approvedBy` / `resolvedBy` —
forged GUIDs in JSON are ignored because the fields do not exist.

### 8a. Existing-database migration (run once, before starting the new build)

Fresh installs just run the updated `sql/08_pos.sql`. Existing `anaya_pos`:

```sql
SET search_path TO pos;
ALTER TABLE day_sessions ADD COLUMN business_date date;
-- Backfill: trading date approximated from opened_at in store time.
-- Asia/Kolkata matches the default Pos:BusinessTimeZone; adjust if the
-- store runs a different timezone/cut-off (cut-off shifts are NOT
-- recoverable for old rows — the approximation is stated, not hidden).
UPDATE day_sessions
   SET business_date = (opened_at AT TIME ZONE 'Asia/Kolkata')::date
 WHERE business_date IS NULL;
ALTER TABLE day_sessions ALTER COLUMN business_date SET NOT NULL;
ALTER TABLE day_sessions ADD COLUMN closed_by uuid;
ALTER TABLE day_sessions ADD COLUMN close_override_reason text;
ALTER TABLE day_sessions ADD COLUMN close_approved_by uuid;
ALTER TABLE day_sessions ADD COLUMN reopen_of_session_id uuid REFERENCES day_sessions(id);
ALTER TABLE day_sessions ADD COLUMN reopen_reason text;
ALTER TABLE day_sessions ADD COLUMN reopen_approved_by uuid;
CREATE INDEX idx_day_sessions_till_business_date ON day_sessions (till_id, business_date);
-- Resolve duplicate OPEN sessions per till FIRST or this fails:
--   SELECT tenant_id, till_id, count(*) FROM day_sessions
--    WHERE status='OPEN' GROUP BY 1,2 HAVING count(*) > 1;
CREATE UNIQUE INDEX uq_day_sessions_one_open_per_till
    ON day_sessions (tenant_id, till_id) WHERE status = 'OPEN';
```

Then create `pos_audit_log` + its three indexes exactly as in the updated
`sql/08_pos.sql` (copy that block; it is `CREATE TABLE`, no seed data).

Identity side, existing tenants: the permission catalog grew 38 → 53
(15 granular `pos.*` codes). New permission rows and role mappings do NOT
appear in an existing tenant database just because the code changed —
re-run tenant seeding for a fresh tenant, or insert the 15 codes and map
them per `PermissionCatalog` (Owner: all; Store Manager: all except the
four identity-manage codes; Cashier: `pos.read`, `pos.sell`,
`pos.day.open`, `pos.sync.write` + orders/returns/customer/inventory/
catalog reads). **Every user must re-login** to receive the new `perm`
claims plus the new `name` and `store_id` claims. Until they do, legacy
`pos.write` implies only `pos.sell` / `pos.day.open` / `pos.sync.write` —
never void, close, resolve or approve (deliberate, reversible).

Cashiers also need `UserStore` assignments (Identity) or every POS store
action fails closed with 403; Owner/Store Manager carry
`pos.store.unrestricted`.

### 8b. Proof steps (live stack: Identity + POS + Postgres)

1. Login as cashier assigned to Store A. Open day at Store A → 201,
   `openedBy` = cashier id, `businessDate` = today (store tz/cut-off from
   `Pos:BusinessTimeZone` / `Pos:BusinessDayCutoff`, default
   Asia/Kolkata / 00:00). Open day claiming Store B → 403.
2. Second open on the same till → 409 (handler check; the partial unique
   index is the race backstop — two parallel opens cannot both land).
3. Create a sale claiming a different store/till than the session → 400.
4. Void a completed sale with a forged `approvedBy` GUID in the body and
   no approver header → 401. With the cashier's own token in
   `X-Approver-Authorization: Bearer …` → 400 (self-approval). With a
   manager token holding `pos.void.approve` → 200; `voidedBy`/`approvedBy`
   are the two real users.
5. Cashier token calling close-day / sync-conflict resolve / audit-log
   → 403 (granular permissions; cashier can sell and open only).
6. Leave a draft sale in the session, close the day → 409 naming the
   blockers. Retry with `forceCloseReason` + manager token holding
   `pos.day.close.override` → 200, override fields recorded.
7. Complete a draft after its session closed → 400.
8. Re-open the same till the same business date without reason/approver
   → 409; with `reopenReason` + manager token holding `pos.day.reopen`
   → 201, `reopenOfSessionId` points at the closed session.
9. `GET /api/audit-log?storeId=…` as manager → DAY_OPENED / SALE_VOIDED /
   DAY_CLOSE_OVERRIDE rows with actor + approver. As cashier → 403.
   Store-scoped manager querying another store → 403.
10. Audit columns: rows written by authenticated calls have non-null
    `created_by`/`updated_by` = the JWT actor.

### 8c. Honest limits

- Manager step-up is the manager's own access token in a header — no PIN
  is stored anywhere. PIN/quick-switch UX is S-E5.3 (Slice 6); the token
  paste in the web till is the interim flow.
- Discount/refund/drawer/reprint permissions are seeded but their
  workflows are Slice 6 (S-E2.3 price authority, S-E2.4 tax authority
  also Slice 6 — client price/tax is still accepted until then).
- Held sales do not exist yet (S-E5.4); drafts are the close blocker.
- Optimistic concurrency: `version` is an EF concurrency token on POS
  aggregates; a stale write returns 409, not 500. Proven by build +
  handler tests here; the two-terminal race itself needs the live stack.
- Verified here: full solution Release build 0/0; POS+Identity harness
  241 pass / 12 pre-existing failures / 25 DB-gated skips. Not verified:
  live Postgres schema/index, Identity-issued claims end to end,
  RabbitMQ, Gateway routing.

## 9. Slice 4 — device provisioning + master sync (S-E3.1–S-E3.5, S-E2.11 remainder)

Prerequisite: run the Slice 4 block at the end of `sql/08_pos.sql` (6 new
tables) and the Catalog PLU block at the end of `sql/02_catalog.sql`.
Re-login so tokens carry the new `pos.device.read` / `pos.device.manage`
permissions (catalog now 55 codes; existing tenants need the two rows
seeded / roles updated — new tenants get them automatically).

1. As manager: `POST /pos/api/devices` `{storeId, tillId, deviceType:"TILL",
   code:"TILL-01", name:"Counter till"}` → 201 with one-time
   `enrolmentCode`. In DB, `enrolled_devices.enrolment_code_hash` is a
   SHA-256 hex, never the code.
2. Open a day on an invented tillId → 403 (unenrolled). Open on TILL-01's
   till before enrolment → 403 (still PENDING).
3. `POST /pos/api/devices/enrol` (header `X-Tenant-Id`) with the code →
   200 + one-time `deviceCredential`; wrong/expired/reused code → 401.
   Open the day now → 201.
4. Create a SKU + set a price (Catalog/Pricing) with RabbitMQ up → POS
   `master_changes` gains SKU + PRICE rows; `GET
   /pos/api/devices/{id}/sync/snapshot` (headers `X-Tenant-Id`,
   `X-Device-Credential`) returns them with `checkpointVersion`.
   `POST .../sync/ack {packVersion: checkpoint}` → 200, `isStale:false`;
   ack beyond latest → 400.
5. Change the price → `GET .../sync/delta?sinceVersion=<checkpoint>`
   returns exactly the price change; fleet `GET /pos/api/devices/fleet`
   shows sync lag 1 until acked. Leave un-acked past
   `Pos:SyncStaleHours` (default 24) → `isStale:true`.
6. `PUT /pos/api/store-masters/assortment` RECALLED with reason → adding
   that SKU to a draft sale → 400 naming RECALLED; delta carries a forced
   BLOCK entry; snapshot keeps the tombstone. DELISTED SKU is absent from
   a fresh snapshot. A store with assortment rows rejects unlisted SKUs.
7. `PUT /pos/api/store-masters/price-list` assigns the store price list;
   enrol/snapshot show it as `effectivePriceListId`; device-level
   `PUT /pos/api/devices/{id}/price-list` overrides it.
8. Heartbeat with queue depth/value/printer → fleet shows them; device
   offline >5 min shows Offline. Revoke the device → heartbeat/sync 401,
   sale create 403, day-open 403. Reissue enrolment → PENDING + new code.
9. Deactivate the SKU in Catalog → delta carries forced BLOCK tombstone;
   sale line for it → 400. No stale sellable copy.

Honest limits: customer + stock pack producers are not built (protocol
entity types reserved; customer identity key not assumed); search-index /
reporting propagation consumers deferred (no search index exists);
queue figures are heartbeat-reported until Slice 5 ingestion; device
credential is a bearer secret (hash at rest) — mTLS/attestation not built;
enrolment endpoint has no rate limiting yet (S-E12 hardening).

## 10. Slice 5 — offline-first PWA + ingestion (S-E4.1–S-E4.6, S-E5.13)

Prerequisites: run the Slice 5 block appended to `sql/08_pos.sql` once on
an existing POS database (new `offline_ingestions` table; nullable
ingestion columns on `sales`; typed/execution columns on
`sync_conflicts`; `last_ingested_*` on `enrolled_devices`). Permission
catalog is now 56 (`pos.offline.override` added): re-seed permissions /
update roles and re-login so the new permission reaches tokens. PWA
install + service worker need HTTPS or localhost.

Live proof steps (Babi's machine, stack up):

1. Enrol this browser: Devices page create TILL device → Sell page
   Offline queue panel → enter device code + one-time enrolment code →
   enrolled; master pack downloads to IndexedDB and acks. Reload: pack
   version/age and device identity persist. DevTools → Application →
   IndexedDB `anaya-pos` shows queue/pack/meta/device stores.
2. Install prompt / manifest: browser offers install; `/offline` loads.
   Stop the frontend server (or DevTools offline) and reload the sell
   page: cached shell opens; queued documents still listed. (Full
   cold-start navigation proof is this step — report what actually
   opens.)
3. Go offline (DevTools), start offline sale, scan/search a pack SKU,
   pay, Complete & queue: sale clears only after the IndexedDB write;
   queue shows QUEUED #sequence with value. Reload offline: still
   queued. Fill storage / block IndexedDB: queueing alarms and the sale
   stays on screen — never silent loss.
4. Bounded authority: queue a sale over `Pos:OfflineMaxSaleValue`
   (default ₹100,000) or with pack older than 168h → blocked; manager
   name+reason override queues it and the override is audited server-side
   at ingestion. Pack >24h warns with age shown.
5. Reconnect → Sync queue now: `POST /pos/api/devices/{id}/ingestion/batch`
   acks per document; entry becomes SYNCED with server sale id +
   business date. Sync again: DUPLICATE ack, no second sale/payment in
   DB, Inventory stock moved once (L1 leg).
6. Conflicts: change pack price / recall SKU while a sale is queued,
   then sync → ACCEPTED_WITH_CONFLICTS (PRICE_VARIANCE / BLOCKED_SKU_SOLD),
   charged price stands on the bill, typed conflict listed, Exceptions
   service opens a POS_SYNC_CONFLICT case (RabbitMQ up). Resolve
   "Accept charged price" → conflict RESOLVED with executed_action +
   executed_at set.
7. Late sale: queue offline, close the day, sync → sale accepted
   unattached on the closed business date, LATE_CLOSED_DAY conflict,
   closed Z/expected cash unchanged. Resolve "Repost to open day" with
   a new day open → sale attaches to the open session. Reverse-sale
   resolution (API, approver step-up token, different person) voids the
   sale and Inventory returns stock.
8. Rejects: tamper a queued document total (export/edit/reimport is not
   supported — use API directly) → REJECTED with reason code; entry
   FAILED, clear blocked until queue export + manager name/reason.
   Offline return over ₹5,000 cap is blocked in UI and rejected by API
   (RETURN_OVER_CAP). Count document syncs once; replay is DUPLICATE.
9. Fleet: `/app/devices` shows server ingestion rejected/conflict counts
   and pending value; device-reported queue labelled separately;
   last ingested sequence advances. Shell sync badge shows
   queued/failed/conflict on every screen; >24h warns, >72h escalates.
10. Demo discrimination: without `ANAYA_DEMO=1`, stop Gateway → sell page
    shows honest offline state + queue panel, no demo figures; devices
    page shows unreachable, not demo fleet. With `ANAYA_DEMO=1` demo is
    watermarked and money actions need acknowledgement. Expired access
    token refreshes once; refused refresh → login, never demo.

Honest limits: non-sale documents (RETURN/COUNT/RECEIVE_DRAFT/
PICK_CONFIRM) are ingested exactly once into the POS ledger and emitted
as `PosOfflineDocumentIngested`; downstream posting consumers in
Returns/Inventory/Warehouse are not built yet. Reverse-sale resolution
is API-complete; the panel exposes accept/repost/acknowledge (approver
step-up UI for reverse is a follow-on). IndexedDB is not app-encrypted
(recorded decision: browser profile + OS lock + revocable device
credential; export before wipe). Stock snapshot for oversell risk is
device-reported; server ATP remains S-E8.9/S-E6.9. Handheld native
scanning remains device-code layer work; this slice is the PWA.

## 11. Slice 6 — POS money authority + lifecycle/cash (S-E2.3–S-E2.10, S-E2.14, S-E5.3–S-E5.12)

Prerequisites: run the Slice 6 block appended to `sql/08_pos.sql` once on
an existing POS database (new `shift_sessions`, `cash_movements`,
`day_close_reports`, `invoice_series`, `sale_line_voids`; money snapshot
columns on `sale_lines`; HELD/cashier/shift/training/invoice-series
columns on `sales`; blind-close columns on `day_sessions`; tender
reference unique index; invoice uniqueness rescoped tenant+store).
Permission catalog is now 60 (`pos.price.override`, `pos.tax.override`,
`pos.hold`, `pos.training` added; cashier also gains `pos.hold` +
`pos.drawer`): re-seed permissions / update roles and re-login.
Seed data needed for live proof: store price-list assignment
(`PUT /pos/api/devices/store-price-lists` or existing Slice 4 route),
SKU + HSN master + price published so the master pack carries
SKU/HSN/PRICE rows (check via device snapshot), then sell online.
Policy config (`Pos:*`, adopted defaults): `PriceIncludesTax=true`,
`CashierDiscountCapPercent=10`, `PayoutApprovalThreshold=5000`,
`VarianceApprovalThreshold=100`, `HoldExpiryHours=4`,
`DrawerLimit=50000`, `StoreStateCode` (unset = intra-state CGST+SGST),
`InvoiceSeriesCode=INV`.

Live proof steps (Babi's machine, stack up):

1. Price authority: API-post a line with `unitPrice: 0.01, taxRate: 0`
   → billed at the pack selling price with HSN GST, `priceSource:
   SERVER_PACK`, CGST/SGST split stored, client claim recorded.
   Change the Pricing price, re-add → new price; the first line's
   snapshot does not move. Remove the HSN master / price → line-add
   fails loudly (never silent 0%); manager override with approver
   token + reason succeeds and is in the audit log.
2. Discount: >10% line discount as cashier → blocked; with manager
   approver token → succeeds, audited. Bill discount prorates to
   lines (shares sum exactly); promotion code with pack rule fields
   (percentOff/threshold/BOGO) records `promotionCode` per line.
3. Tender: UPI overpay → rejected (change is cash-only); duplicate
   UPI reference → 409; complete with AUTHORISED UPI → blocked until
   captured; split cash+UPI completes; remove-tender pre-completion
   is audited. CREDIT without customer/due date → rejected.
4. Invoice series: draft shows `DRAFT-…` placeholder; completion
   allocates `INV/<FY>/000001` per store; second store starts its own
   series; abandoned draft burns no number; `GET
   /pos/api/lifecycle/invoice-gaps?storeId=` lists missing serials;
   offline block allocation reserves a range.
5. Shift + hold: sign on shift (sell page), sell → sale carries
   cashier+shift; second cashier cannot sell on the till until
   sign-off. Hold a sale (F2), recall it from the held list (cross-till
   with target session), complete it.
6. Drawer + blind close: record PAID_OUT/PETTY/REFUND_CASH movements;
   X-report shows tender/tax/movement breakdown live. Close day:
   expected cash is NOT shown or pre-filled; count denominations;
   variance beyond ₹100 without reason+manager → blocked; close
   succeeds with expected including refunds/payouts (no false
   shortage), Z number sequential, Z snapshot frozen — a late offline
   sync afterwards does not change it; Z reprint marked DUPLICATE.
7. Void/line-void: remove a draft line → `sale_line_voids` evidence +
   audit. Void a completed sale in the open day → tenders REFUNDED,
   VOID_CASH_BACK movement, stock returns (L2). Void after close →
   rejected with return-path guidance.
8. Training: manager with `pos.training` completes a training sale →
   no invoice serial, no stock movement, excluded from X/Z/expected.
9. Offline regression (Slice 5 intact): queue an offline sale, change
   pack price, sync → charged price stands, PRICE_VARIANCE conflict,
   sale accepted; tax-inclusive offline total matches the device bill.

Honest limits: promotion rules apply only when the Pricing pack payload
carries rule fields (full pricing engine S-E9.7, Slice 11); voucher/
gift-card balance ledger and credit-limit check live in
Customer/Finance (S-E2.9 remainder — reference uniqueness + customer/
due-date enforced here); receipt is a structured document + reprint
control (thermal rendering/printer queue is the peripheral layer,
S-E5.9/S-E5.10 remainder); PIN quick-switch and customer display not
built; serial-required enforcement depends on pack payload flag
(S-E2.14 remainder: UoM/pack multiplier/expiry block built).

## Slice 7 addendum — handheld tasks, labels, price check (2026-12-19)

Run the appended Slice 7 block in `sql/08_pos.sql` once on existing DBs
(`handheld_tasks`, `label_print_jobs`, ingestion document-type check
now includes `SCAN_DEDUCT`). Permission catalog 60 → 63
(`pos.handheld.read/manage`, `pos.label.print`): re-seed permissions
and re-login. Verify: create/claim/complete a task at
`/api/handheld/tasks` (second operator cannot take a claimed task);
`GET /api/handheld/price-check?skuId&storeId` answers from the pack
and starts no sale; label queue at `/api/handheld/labels` is PRINTED
only on explicit mark, reprint is a linked job. Offline
COUNT/RECEIVE_DRAFT/PICK_CONFIRM/SCAN_DEDUCT documents must carry
scanned lines; the ingested event now carries them to consumers.

## Slice 10 Part B addendum — till customer linking + customer pack (2026-12-20)

Prerequisites: Slice 10 Part A live (CUSTOMER_EXIT_CHECK §7); run the
Part B DDL blocks in `sql/08_pos.sql` + `sql/10_returns.sql` once;
re-seed Identity permissions (catalog 81, new `pos.customer.attach`)
and re-login (cashier must NOT have it, manager must).

1. **Attach pre-completion:** draft sale → `PUT /pos/api/sales/{id}/customer`
   `{customerId, customerPhone}` → sale shows customer + phone snapshot;
   change customer, then clear with `customerId: null` (walk-in).
   Audit rows `CUSTOMER_ATTACHED`/`CUSTOMER_DETACHED`, phone masked.
2. **Customer tenders fail-closed:** walk-in sale + CREDIT/POINTS/COUPON
   payment → 400. Attached customer + CREDIT with free-text reference →
   400; reference = customer id + due date → AUTHORISED. POINTS with
   reference `PTS:{saleId}:{points}` → AUTHORISED; malformed → 400.
   COUPON code normalised uppercase. Changing/detaching the customer
   while a counting customer tender exists → 400 (remove tender first).
3. **Completion settle:** till completes a sale with POINTS + COUPON +
   CREDIT tenders → Customer balances move exactly once (points down,
   coupon REDEEMED against the sale, udhaar due up), tenders CAPTURED,
   sale COMPLETED, earn posts. Retry completion after a lost response:
   no double debit/redeem. Over-limit udhaar → completion refused,
   sale stays DRAFT. Void the sale → redeem/coupon/udhaar reversed by
   the Customer consumer, earn clawed back.
4. **Attach-after:** completed walk-in sale → cashier
   `POST /pos/api/sales/{id}/customer/attach-after` → 403; manager →
   200, audit `CUSTOMER_ATTACHED_AFTER_SALE`, points earn once
   (redeliver `PosSaleCustomerAttached`: no second earn). Completed
   sale with a customer: attach-after/change/detach all refused.
5. **Customer pack producer:** quick-create + earn + set udhaar limit
   in Customer → device snapshot/delta contains `CUSTOMER` rows
   (scope ALL) with phone/name/tier/points/udhaar/consent only — no
   address/email. Merge two customers → loser delta is forced BLOCK
   with survivor pointer, PII gone; survivor snapshot shows combined
   balances. Erase → forced DELETE delta; fresh snapshot excludes the
   erased customer. Bootstrap on an existing tenant:
   `POST /customer/api/customers/till-sync/republish`, then snapshot.
6. **Offline:** enrol device, sync pack, go offline: attach by phone
   from pack (stale label with pack version), points/udhaar bounded
   by pack figures, coupon refused offline, quick-create refused.
   Queue + sync a sale with POINTS/CREDIT tenders → sale ingested,
   conflicts `LOYALTY_REDEEM_OFFLINE`/`CREDIT_OFFLINE` opened, no
   Customer debit/redeem posted silently; manager reconciles.
   Attach a customer not in the pack → `CUSTOMER_UNKNOWN_OFFLINE`.
7. **Browser:** sell screen picker (lookup, quick-create + consent,
   walk-in), points/udhaar shown, Udhaar/Points/Coupon tenders,
   receipt attach-after; `/app/customers` search/profile/merge/erase
   gating. Demo figures only with `ANAYA_DEMO=1`.

## Slice 11 addendum — tax engine + promotion stacking (2026-12-20)

No POS DDL. Verify: inclusive bill totals unchanged from Slice 6
(1180 @18% → taxable 1000, CGST/SGST 90/90; inter-state IGST 180);
two stackable promotions combine on remaining net and both codes show
on the line; exclusive promotion refuses a second; duplicate code
refused; offline charged-price-stands unchanged. Partial: multiple
coupon tenders at till; POS resolves tax rate from master pack, not
online Catalog resolver.
