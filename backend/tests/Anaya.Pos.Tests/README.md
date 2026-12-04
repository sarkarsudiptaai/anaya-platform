# Anaya.Pos.Tests

Tests for the POS service (5008) — day sessions, sales, payments, voids,
offline sync queue and sync conflicts — per SERVICE_BLUEPRINT.md v2.

## Layout

| File | Tests | What it covers |
| --- | --- | --- |
| `ResultTests.cs` | 6 unit | Shared-Kernel `Result<T>` semantics (success/failure, `ValueOrDefault`, equality). Copied from Warehouse. |
| `DomainTests.cs` | 76 unit | Every entity factory: valid + each validation failure; Id-fix proof (the outbox aggregate id must equal the entity id, because the id is assigned in the private constructor); day-session / sale / void lifecycles and wrong-state transitions; tax rounding (AwayFromZero); payment status machine; offline-queue and sync-conflict transitions. |
| `HandlerTests.cs` | 74 unit | Every command + query (17 commands, 12 queries) against hand-written in-memory fakes; asserts outbox rows carry the real aggregate id, wrong-state → 400, uniqueness/in-use → 409, idempotency replay returns the original document, sale rules (OPEN day session required, payments cover the total, voided sale cannot be voided again), close-day expected-cash math (opening cash + cash taken on COMPLETED sales, capped per sale at its grand total, only AUTHORISED/CAPTURED CASH payments, VOIDED/RETURNED and DRAFT sales excluded), and the offline retry gate (a CONFLICT entry is retriable only after its conflict is resolved). |
| `ValidatorTests.cs` | 29 unit | One fact per validator (17 commands + 12 queries — the brief's "16 commands" was a miscount; 17 command files exist on disk), asserting the `Request.*` property names FluentValidation reports. |
| `PosDbTests.cs` | 8 DB-gated | Real EF repositories against PostgreSQL: day-session round-trip + outbox row, the full open-day → sale → payment → close-day flow, void through real repositories, unique constraints (invoice number, idempotency key), FK enforcement (sale line with unknown sale), tenant filter hiding other tenants' rows, `EfInboxStore` exactly-once (second recording returns false), offline queue + conflict round-trip. |
| `PosApiTests.cs` | 12 (6 unit + 6 DB-gated) | WebApplicationFactory with auth enforced: /health 200, /health/ready 503 without a database, anonymous → 401, read-only token → 403, invalid body → 400, unknown ids → 404, the full day flow over HTTP, idempotency replay (200, original sale) + duplicate invoice (409), void over HTTP (self-approval → 400, second void → 400), offline conflict → resolve → retry → mark-synced over HTTP. |

Totals: **205 tests** — **191 unit + 14 DB-gated**, counted on disk
(`grep -c '^\s*\[Fact\]'` = 191, `grep -c '^\s*\[RequiresPostgres\]'` = 14;
no `[Theory]`s).

## Running

```powershell
# Unit tests only (no database needed):
dotnet test tests/Anaya.Pos.Tests/Anaya.Pos.Tests.csproj -c Release

# Full suite (needs PostgreSQL with sql/08_pos.sql applied):
$env:POS_TEST_CONNECTION = "Host=localhost;Port=5432;Database=anaya_pos;Username=anaya;Password=<redacted>"
dotnet test tests/Anaya.Pos.Tests/Anaya.Pos.Tests.csproj -c Release
```

`RequiresPostgresAttribute` (extends `FactAttribute`) skips the DB-gated
tests when `POS_TEST_CONNECTION` is not set, so the unit suite always runs
clean without a database.

SQL schema: `~/workspace/your_files/anaya-backend-framework/sql/08_pos.sql`
(9 tables: `day_sessions`, `sales`, `sale_lines`, `sale_payments`,
`voids`, `offline_sync_queue`, `sync_conflicts`, `outbox_events`,
`inbox_events` — schema `pos`). No EF migrations — the SQL file owns the
schema; run it against the test database before the DB-gated tests.

## Notes

- **No Moq.** Fakes are hand-written in-memory repositories in
  `HandlerTests.cs` (`InMemoryRepository<T>` + `FakeUnitOfWork`).
- **Staging fake.** `InMemoryRepository<T>` stages `Add`ed entities in a
  pending list until `Flush()` (called by `FakeUnitOfWork.SaveChangesAsync`),
  because EF Core queries do not see entities added but not yet saved.
  `AddSaleLine` relies on this: it adds the line, lists the sale's lines,
  then adds the new line to the list before recalculating — a naive
  immediately-visible fake would double-count the new line. `Remove`
  takes effect immediately (EF Core queries exclude Deleted entities).
  `Seed(T)` bypasses staging for test seeds.
- **Api tests mint their own JWTs** (HMAC-SHA256, test signing key,
  `pos.read`/`pos.write` perms) — POS only validates Identity's tokens,
  it never logs anyone in, so no Identity service or Keycloak is needed.
- **POS has no consumers.** It publishes 6 events
  (`PosDaySessionOpened`, `PosDaySessionClosed`, `PosSaleCompleted`,
  `PosSaleVoided`, `PosOfflineSyncCompleted`, `PosSyncConflictRaised`)
  and consumes none; the only hosted service is the OutboxRelayWorker.
  `Sale.RETURNED` exists in the DDL only — no command sets it yet (the
  Returns service, 5010, will).
- **Known in-memory caveat** (same as Warehouse's ReceiveStockTransfer):
  `MarkOfflineSyncConflict` mutates the entry to CONFLICT before creating
  the SyncConflict row, so a failure after the mark would leave the entry
  conflicted in memory. Tests never assert entry state after a failed
  mark-conflict.
