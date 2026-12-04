# Anaya.Finance.Tests

Tests for the Finance service (5012) — the chart of accounts, double-entry
journal, payables, receivables, payments, settlements, bank accounts and
budgets — per SERVICE_BLUEPRINT.md v2.

## Layout

| File | Tests | What it covers |
| --- | --- | --- |
| `ResultTests.cs` | 7 unit | Shared-Kernel `Result<T>` semantics (success/failure, `ValueOrDefault`, equality, `SuccessReplay`). Copied from Returns. |
| `DomainTests.cs` | 102 unit | Every entity factory: valid + each validation failure; Id-fix proof (the outbox aggregate id must equal the entity id, because the id is assigned in the private constructor); the GL account lifecycle (ACTIVE ⇄ INACTIVE); the journal lifecycle (DRAFT → POSTED → REVERSED, posted entries never edited, balance rule on totals); the journal line rule (exactly one side, never both and never neither); payable/receivable lifecycles (OPEN → PARTIAL → PAID by payments, OVERDUE by the sweep, amount frozen once a payment has landed, payment from OVERDUE still moves to PARTIAL/PAID); the payment rule (exactly one payable or one receivable, CASH/BANK/UPI/CARD only); the settlement lifecycle (DRAFT → COMPLETED/FAILED, reconciled only once completed, never twice); the budget lifecycle (DRAFT → APPROVED, frozen once approved). |
| `HandlerTests.cs` | 126 unit | Every command + query (32 commands, 17 queries) against hand-written in-memory fakes; asserts outbox rows carry the real aggregate id, wrong-state → 400, uniqueness/in-use → 409, the journal balance rule (unbalanced or empty entry cannot post, lines only on DRAFT entries against ACTIVE accounts), the idempotency replay (same key returns the original entry with `IsReplay`, no second row), the payment cap (a payment cannot exceed the outstanding amount; a second payment uses what is left; payment from OVERDUE still closes the parent), the overdue sweeps (past-due OPEN/PARTIAL only, count returned, no save when nothing is due), and that a second payable for the same invoice is a second payable, not a replay. Finance has no consumers, so there are no consumer facts. |
| `ValidatorTests.cs` | 47 unit | One fact per validator (30 commands + 17 queries), asserting the `Request.*` property names FluentValidation reports. The two MarkOverdue sweep commands have no validator by design, so there is no fact for them. |
| `FinanceDbTests.cs` | 6 DB-gated | Real EF repositories against PostgreSQL: GL account round-trip + outbox row, the full GL account → journal → post → payable → payment → settlement flow, unique constraints (GL code per tenant, journal entry number per tenant, idempotency key globally), FK enforcement (journal lines need their entry and GL account, payments need their payable, deleting an entry with lines is refused — Restrict), tenant filter hiding other tenants' rows, `EfInboxStore` exactly-once (second recording returns false). |
| `FinanceApiTests.cs` | 14 (6 unit + 8 DB-gated) | WebApplicationFactory with auth enforced: /health 200, /health/ready 503 without a database, anonymous → 401, read-only token → 403, invalid body → 400, unknown ids → 404, all list/detail endpoints return the paged shape / 200, the full money flow over HTTP (GL accounts → journal entry → lines → post → payable → payments with an overpayment refused → settlement → complete → reconcile, with the outbox rows), the journal-entry replay (200, same id) and duplicate-number 409, the GL account flow (rename, deactivate/activate, guarded delete with a child account), the budget flow (update, approve, frozen once approved), the bank account flow, and the overdue sweeps over HTTP (count returned, parents marked OVERDUE). |

Totals: **302 tests** — **288 unit + 14 DB-gated**, counted on disk
(`grep -c '^\s*\[Fact\]'` = 288, `grep -c '^\s*\[RequiresPostgres\]'` = 14;
no `[Theory]`s).

## Running

```powershell
# Unit tests only (no database needed):
dotnet test tests/Anaya.Finance.Tests/Anaya.Finance.Tests.csproj -c Release

# Full suite (needs PostgreSQL with sql/12_finance.sql applied):
$env:FINANCE_TEST_CONNECTION = "Host=localhost;Port=5432;Database=anaya_finance;Username=anaya;Password=<redacted>"
dotnet test tests/Anaya.Finance.Tests/Anaya.Finance.Tests.csproj -c Release
```

`RequiresPostgresAttribute` (extends `FactAttribute`) skips the DB-gated
tests when `FINANCE_TEST_CONNECTION` is not set, so the unit suite always runs
clean without a database.

SQL schema: `~/workspace/your_files/anaya-backend-framework/sql/12_finance.sql`
(11 tables: `gl_accounts`, `journal_entries`, `journal_lines`, `payables`,
`receivables`, `payments`, `settlements`, `bank_accounts`, `budgets`,
`outbox_events`, `inbox_events` — schema `finance`). No EF migrations — the
SQL file owns the schema; run it against the test database before the
DB-gated tests.

## Notes

- **No Moq.** Fakes are hand-written in-memory repositories in
  `HandlerTests.cs` (`InMemoryRepository<T>` + `FakeUnitOfWork`).
- **Staging fake.** `InMemoryRepository<T>` stages `Add`ed entities in a
  pending list until `Flush()` (called by `FakeUnitOfWork.SaveChangesAsync`),
  because EF Core queries do not see entities added but not yet saved.
  `Remove` takes effect immediately (EF Core queries exclude Deleted
  entities). `Seed(T)` bypasses staging for test seeds.
- **Api tests mint their own JWTs** (HMAC-SHA256, test signing key,
  `finance.read`/`finance.write` perms) — Finance only validates Identity's
  tokens, it never logs anyone in, so no Identity service or Keycloak is
  needed.
- **Finance has no consumers.** It publishes 9 events
  (`GlAccountCreated`, `JournalEntryPosted`, `JournalEntryReversed`,
  `PayableCreated`, `ReceivableCreated`, `PaymentRecorded`,
  `SettlementCompleted`, `BankAccountCreated`, `BudgetApproved`) and
  consumes none; the only hosted service is the OutboxRelayWorker.
  `IInboxStore` / `EfInboxStore` exist only because Infrastructure implements
  the interface (the Warehouse lesson) and the DB tests prove it records
  exactly once. A consumer on Procurement's InvoiceMatched, Orders'
  OrderConfirmed or POS's PosSaleCompleted would need the posting rules
  (which GL accounts each event hits), and the chart of accounts is
  structure only until the Phase 6 freeze (D-4 deferred), so none is
  invented here.
- **Only CreateJournalEntry carries an idempotency key** — a repeat returns
  the original entry with `IsReplay` (200 over HTTP, 201 on a fresh create,
  the 2026-12-04 convention). A second payable for the same invoice is a
  second payable, not a replay — the DDL gives payables no key.
- **Settlement completion is a recorded decision, not a computed proof** —
  the DDL gives settlements no line items, so nothing here can prove the
  run's items were fully paid; the amount is recorded as entered.
- **Budget is a planning figure only** — nothing enforces spending against
  it; the DDL states no enforcement rule, and none is invented here.
- **Payment cap is read-then-write** — two concurrent payments against the
  same parent could both pass the cap; the DDL carries no guard and this
  codebase takes no row locks in handlers. Documented in the handler, not
  tested (a race cannot be proven with the in-memory fakes).
