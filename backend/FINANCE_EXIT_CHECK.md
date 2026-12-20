# Finance (5012) — Exit Check

Run this on your machine, from a fresh extraction of `anaya-service-template.zip`.
It proves Finance end to end: the chart of accounts, journal entries with
balanced lines, payables and receivables, payments against them, settlements,
bank accounts and budgets.

The money legs arrive through this API by operator/system calls, not by
inbound events — Finance consumes nothing. A consumer on Procurement's
`InvoiceMatched`, Orders' `OrderConfirmed` or POS's `PosSaleCompleted`
would need the posting rules (which GL accounts each event hits), and the
chart of accounts is structure only until the Phase 6 freeze (D-4,
built-in GL vs external accounting, formally deferred) — none invented.
When that freeze lands, those three consumers are the likely additions.

## 0. Prerequisites

- PostgreSQL running. Create the database and run the schema:
  - `createdb anaya_finance`
  - `psql -d anaya_finance -f sql/12_finance.sql` (11 tables, schema `finance`)
- `sql/12_finance.sql` is bundled in this zip (see `sql/README.md`).
- Identity (5001) running with Keycloak, and a platform JWT with
  `finance.read` / `finance.write` — same token flow as
  `IDENTITY_EXIT_CHECK.md`. The OWNER role carries both.
- Start Finance: `docker compose up -d finance-api` (port 5012), or run
  the Api from the project folder:
  `dotnet run --project src/Services/Finance/Anaya.Finance.Api -c Release`
  (run it from the Api project folder so appsettings resolve; port 5012).

## 1. Smoke

- `GET /health` → 200. `GET /health/ready` → 503 without a DB, 200 with one.
- `GET /swagger/v1/swagger.json` → 200. Swagger lists **30 `/api` paths,
  49 operations** across 8 controllers.
- Anonymous `GET /api/gl-accounts`, `/api/journal-entries` → 401 (the
  fallback authenticated-user policy). A token with only `finance.read`
  calling `POST /api/gl-accounts` → 403.

## 2. Tests

```bash
cd tests/Anaya.Finance.Tests
dotnet test
```

Expect: **302 tests total — 288 unit pass, 14 DB-gated**
(env `FINANCE_TEST_CONNECTION`; they skip, not fail, without it).
The DB tests prove the full GL → journal → post → payable → payments →
settlement flow, the unique constraints (GL code per tenant, entry number
per tenant, idempotency key globally), FK enforcement, the tenant filter,
and the inbox exactly-once write against real Postgres. The Api tests
prove the HTTP flows below against a WebApplicationFactory with auth
enforced.

## 3. One day's money end to end

Get a token first (see §0), then Swagger: http://localhost:5012/swagger —
POST in this order, copying the `id` out of each response.

1. GL accounts: `POST /api/gl-accounts`
   `{"code":"CASH-1","name":"Cash","accountType":"ASSET","parentId":null}` →
   201, `status` ACTIVE; copy `id` as `<cash-id>`.
   `POST /api/gl-accounts`
   `{"code":"REV-1","name":"Revenue","accountType":"REVENUE","parentId":null}` →
   201 ACTIVE; copy `id` as `<revenue-id>`.
2. Journal entry: `POST /api/journal-entries`
   `{"entryNumber":"JE-1","entryDate":"2026-12-04","sourceType":"MANUAL","sourceId":"<any-guid>","narration":"Day sale","idempotencyKey":"KEY-1"}`
   → 201, `status` DRAFT; copy `id` as `<entry-id>`.
3. Lines: `POST /api/journal-entries/<entry-id>/lines`
   `{"glAccountId":"<cash-id>","debit":330,"credit":0}` → 201.
   `POST /api/journal-entries/<entry-id>/lines`
   `{"glAccountId":"<revenue-id>","debit":0,"credit":330}` → 201.
   `GET /api/journal-entries/<entry-id>/lines` → `total` **2**.
   (Each line carries exactly one side — debit or credit, never both,
   never neither; the domain enforces it more strictly than the DDL.)
4. Unbalanced entry: create a second entry with one debit line of 100
   only, then `POST /api/journal-entries/<second-id>/post` → **400**
   (debits must equal credits before posting).
5. Post: `POST /api/journal-entries/<entry-id>/post` → 200, `status`
   POSTED.
6. A posted entry is append-only history: `PUT /api/journal-entries/<entry-id>`
   `{"narration":"Changed","entryDate":"2026-12-05"}` → **400**;
   `DELETE /api/journal-entries/<entry-id>` → **400**. A correction is a
   reversing entry (`POST /api/journal-entries/<entry-id>/reverse` marks
   it REVERSED and creates the new entry with sourceType
   `JOURNAL_REVERSAL`) — never an edit.
7. Payable: `POST /api/payables`
   `{"supplierId":"<supplier-guid>","invoiceId":"<invoice-guid>","amount":1780,"dueDate":"2026-12-31"}`
   → 201, `status` OPEN; copy `id` as `<payable-id>`. (The supplier and
   invoice ids are plain uuids — Procurement owns those records; Finance
   does not validate them across services.)
8. First payment: `POST /api/payments`
   `{"payableId":"<payable-id>","receivableId":null,"amount":1000,"method":"BANK","paidAt":"<now>","reference":"NEFT-1"}`
   → 201. `GET /api/payables/<payable-id>` → `status` **PARTIAL**.
9. Overpayment: a second payment of 1000 → **400** (only 780 is still
   outstanding — a payment can never exceed what is owed).
10. Second payment: `{"payableId":"<payable-id>","receivableId":null,"amount":780,"method":"BANK","paidAt":"<now>","reference":"NEFT-2"}`
    → 201. `GET /api/payables/<payable-id>` → `status` **PAID**.
    `GET /api/payments?payableId=<payable-id>` → `total` **2**.
11. Settlement: `POST /api/settlements`
    `{"settlementDate":"2026-12-04","method":"BANK","amount":5330}` → 201,
    `status` DRAFT; copy `id` as `<settlement-id>`.
    `POST /api/settlements/<settlement-id>/complete` → 200 COMPLETED.
    `POST /api/settlements/<settlement-id>/reconcile` → 200,
    `reconciled` true.

## 4. Replay, guards and the other flows

- **Idempotent replay:** `POST /api/journal-entries` again with the same
  `idempotencyKey` (`KEY-1`) → **200** with the original entry (not a
  second row). The same `entryNumber` with a different key → **409**.
  Only journal creation carries an idempotency key — no other create in
  this service does.
- **GL delete guard:** deleting an account that has child accounts or
  journal lines → **409**. (See `GlAccountFlow` in the Api tests.)
- **Budget:** create → update → approve → frozen. Updating or deleting
  an APPROVED budget → 400; a budget is a planning figure only, no
  enforcement is invented. (See `BudgetFlow` in the Api tests.)
- **Bank account:** create → update → deactivate → activate → delete.
  Only the masked number is stored. (See `BankAccountFlow`.)
- **Overdue sweeps:** `POST /api/payables/mark-overdue` and
  `POST /api/receivables/mark-overdue` return the count of rows moved to
  OVERDUE (past-due OPEN/PARTIAL only). (See `MarkOverdueFlow`.)
- **Receivables** mirror payables: create with `b2bCustomerId` +
  `orderId`, pay against them the same way, same PARTIAL/PAID movement.
  (See `CreateReceivableAsync` in the Api tests.)

## 5. Verify in the database (the proof)

```sql
-- the chart and the day's money
SELECT code, account_type, status FROM finance.gl_accounts;
SELECT entry_number, status, total_debit, total_credit FROM finance.journal_entries;
SELECT gl_account_id, debit, credit FROM finance.journal_lines ORDER BY created_at;
SELECT amount, status FROM finance.payables;
SELECT amount, method, reference FROM finance.payments ORDER BY created_at;
SELECT amount, method, status, reconciled FROM finance.settlements;
-- the outbox events were written in the same transactions, then published
SELECT event_type, aggregate_id, status, published_at FROM finance.outbox_events
 ORDER BY occurred_at DESC;
```

Expect: two ACTIVE accounts (CASH-1 ASSET, REV-1 REVENUE); one POSTED
entry JE-1 with total debit = total credit = 330 and two lines (330/0,
0/330); one PAID payable of 1780 with two payments (1000 NEFT-1, 780
NEFT-2); one COMPLETED settlement of 5330, reconciled. Outbox shows
`GlAccountCreated` (×2), `JournalEntryPosted`, `PayableCreated`,
`PaymentRecorded` (×2, each carrying its outstanding-after), and
`SettlementCompleted` — each with the real aggregate id.
`status = PUBLISHED` within ~5 seconds if RabbitMQ is up (the relay polls
every 5s); `PENDING` if no broker is running. One caveat: the Api test
asserts `OnlyContain(PENDING)` — if RabbitMQ *is* running on your machine
the relay flips rows to PUBLISHED on its 5-second pass, so that
assertion can fail there while the service is behaving correctly.
The `inbox_events` table exists but stays empty: Finance publishes only
and consumes nothing.

## 6. Notes and limits

- **Journal balance rule:** debits must equal credits before posting,
  enforced in the domain. Lines are added only to DRAFT entries against
  ACTIVE accounts; posted entries are never edited or deleted.
- **Payment cap:** a payment cannot exceed the outstanding amount
  (amount − payments so far) → 400; the parent status is recomputed in
  the same unit of work. Known limit, documented in the handler: the
  check is read-then-write, so two concurrent payments could both pass
  the cap — the DDL carries no guard.
- **Settlement completion is a recorded decision, not a computed proof:**
  the DDL gives settlements no line items, so completion does not verify
  the money — it records that a person closed it.
- **No consumers, by design:** the money legs arrive through this API.
  The three likely consumers (InvoiceMatched → payable, OrderConfirmed
  → receivable settling the B2B credit reserve, PosSaleCompleted → sale
  money leg) need the chart of accounts, which is structure only until
  the Phase 6 freeze. `IInboxStore` exists anyway for the first consumer.
- **Tests:** 302 total (288 unit + 14 DB-gated, env
  `FINANCE_TEST_CONNECTION`). `dotnet test` cannot run in this VM (the
  sandbox redirects .NET localhost TCP, so vstest's testhost never
  connects) — run it on your machine. The 14 DB-gated tests skip, not
  fail, without the connection string.
- **Not verified here:** DB-backed behaviour, authenticated calls, and
  outbox publish — no Postgres/RabbitMQ/Keycloak in this VM. This check is
  the place they are proven.
- **Docker:** `finance-api` is in `docker-compose.yml` (port 5012,
  database `anaya_finance` on the shared `postgres` container).
- **Builder note:** the Domain-local `IAuditable` / `IHasTenant` /
  `IHasCreatedAt` interfaces are the established pattern — every
  service's Domain defines them identically (the Shared Kernel carries
  no audit interfaces). Finance follows it; there is nothing to fix.

## Slice 12 addendum — simple traditional books (live proof on Babi's machine)

Preconditions: run Slice 12 DDL blocks (12_finance/04_procurement/
10_returns) once; re-seed permissions (89) + re-login; Finance consumer
queues appear on RabbitMQ (`finance.*`, 13 queues).

1. POS sale (split cash/UPI/udhaar) → day book balanced entry, sales
   register row, cash/bank/udhaar legs; redelivery does not double-post.
2. GRN with unit cost → Inventory/Purchase entry; GRN without cost →
   failed-posting queue entry, no guessed value.
3. Supplier invoice matched/approved → payable once (duplicate approval
   no second payable), purchase register + GST input leg.
4. Refund → sales-returns + GST reversal entry, settlement queue item.
5. POS day close with variance → settlement item + cash-variance entry.
6. COD collected short + courier settlement approved → queue items,
   bank/shortage/charge entry balances, shortage visible.
7. Udhaar debit (non-POS) + repay FIFO across receivables; excess
   repayment cased, not booked as income.
8. Loyalty liability report → snapshot + delta entry; COGS known →
   COGS/Inventory entry, COGS unknown → failed-posting case.
9. Expense entry + gift card issue/partial redeem/exhaust; over-redeem
   refused; summary cards move.
10. Period close → back-dated posting refused/cased; reopen works;
    lock is terminal.
11. Statement import (same importKey twice = duplicates skipped) →
    auto-match exact reference/amount; ambiguous stays unmatched.
12. Payment proposal: maker cannot approve own; checker approves;
    execute posts net + TDS payable; payable reduces by gross.
13. Budget check WARN allows with message, BLOCK refuses over-budget.
14. Export sales-register CSV + gst-summary JSON download; mapped
    account codes appear. Import opening-balances twice with same
    idempotency key → second is replay, balances unchanged; import log
    shows per-row accept/reject. Payment/receipt confirmations apply
    once per reference.
15. `/app/finance` loads live (no demo figures when backend stopped);
    nav hidden without `finance.read`; approve/export actions gated.
