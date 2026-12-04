# Anaya.Returns.Tests

Tests for the Returns service (5010) — returns, inspections, refunds and
exchanges — per SERVICE_BLUEPRINT.md v2.

## Layout

| File | Tests | What it covers |
| --- | --- | --- |
| `ResultTests.cs` | 6 unit | Shared-Kernel `Result<T>` semantics (success/failure, `ValueOrDefault`, equality). Copied from POS. |
| `DomainTests.cs` | 65 unit | Every entity factory: valid + each validation failure; Id-fix proof (the outbox aggregate id must equal the entity id, because the id is assigned in the private constructor); the return lifecycle (RECEIVED → UNDER_INSPECTION → one of RESTOCKED / EXCHANGED / REFUNDED / DISPOSED → CLOSED, no second outcome); the line accounting (restocked + disposed ≤ returned); the refund lifecycle (PENDING → APPROVED → PROCESSED, FAILED from PENDING or APPROVED); exchange price difference (negative allowed — the customer is owed). |
| `HandlerTests.cs` | 80 unit | Every command + query (14 commands, 9 queries) against hand-written in-memory fakes; asserts outbox rows carry the real aggregate id, wrong-state → 400, uniqueness/in-use → 409, idempotency replay returns the original return, return rules (lines only added/removed while RECEIVED, line inspection only while UNDER_INSPECTION, outcome needs the matching inspection + fully accounted lines + something actually restocked/disposed, outstanding refund blocks restock/dispose/exchange, refund cap cumulative across non-FAILED refunds and freed when a refund fails, refund only after an inspection, exchange only after an inspection). |
| `ValidatorTests.cs` | 23 unit | One fact per validator (14 commands + 9 queries), asserting the `Request.*` property names FluentValidation reports. |
| `ReturnsDbTests.cs` | 7 DB-gated | Real EF repositories against PostgreSQL: return + line round-trips + outbox rows, the full create → inspect → restock → close flow, the refund create → approve → process flow marking the return REFUNDED, unique constraints (return number, idempotency key), FK enforcement (line/inspection/refund/exchange need a return), tenant filter hiding other tenants' rows, `EfInboxStore` exactly-once (second recording returns false). |
| `ReturnsApiTests.cs` | 15 (6 unit + 9 DB-gated) | WebApplicationFactory with auth enforced: /health 200, /health/ready 503 without a database, anonymous → 401, read-only token → 403, invalid body → 400, unknown ids → 404, all five list endpoints return the paged shape, the full restock flow over HTTP (create → start-inspection → inspect → update line → mark-restocked → close, with the outbox rows), the refund flow over HTTP (create → approve → process → REFUNDED), the exchange flow, the disposal flow, idempotency replay + duplicate number 409, the refund cap over HTTP (second refund exceeding the returned value → 400). |

Totals: **196 tests** — **180 unit + 16 DB-gated**, counted on disk
(`grep -c '^\s*\[Fact\]'` = 180, `grep -c '^\s*\[RequiresPostgres\]'` = 16;
no `[Theory]`s).

## Running

```powershell
# Unit tests only (no database needed):
dotnet test tests/Anaya.Returns.Tests/Anaya.Returns.Tests.csproj -c Release

# Full suite (needs PostgreSQL with sql/10_returns.sql applied):
$env:RETURNS_TEST_CONNECTION = "Host=localhost;Port=5432;Database=anaya_returns;Username=anaya;Password=<redacted>"
dotnet test tests/Anaya.Returns.Tests/Anaya.Returns.Tests.csproj -c Release
```

`RequiresPostgresAttribute` (extends `FactAttribute`) skips the DB-gated
tests when `RETURNS_TEST_CONNECTION` is not set, so the unit suite always runs
clean without a database.

SQL schema: `~/workspace/your_files/anaya-backend-framework/sql/10_returns.sql`
(7 tables: `returns`, `return_lines`, `inspections`, `refunds`, `exchanges`,
`outbox_events`, `inbox_events` — schema `returns`). No EF migrations — the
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
  `returns.read`/`returns.write` perms) — Returns only validates Identity's
  tokens, it never logs anyone in, so no Identity service or Keycloak is
  needed.
- **Returns has no consumers.** It publishes 6 events
  (`ReturnReceived`, `ReturnInspected`, `ReturnRestocked`,
  `ReturnDisposed`, `ReturnRefunded`, `ReturnExchanged`) and consumes
  none; the only hosted service is the OutboxRelayWorker. `IInboxStore` /
  `EfInboxStore` exist only because Infrastructure implements the
  interface (the Warehouse lesson) and the DB tests prove it records
  exactly once — it stays in place for the first consumer this service
  gets.
- **Known in-memory caveat** (same shape as Orders'
  MarkDeliveryDelivered): the fake unit of work has no transaction, so a
  handler that mutates entities and then fails leaves the mutations in
  memory. The one place that bites is `CreateExchange`: it adds the
  exchange row before marking the return EXCHANGED. Tests never assert
  exchange state after a failed create-exchange — they assert the
  failure result instead.
- **Idempotency replay status (flagged, not settled):** the Returns
  controller returns `CreatedAtAction` unconditionally on success, so
  an idempotency replay over HTTP is **201**, and the Api test asserts
  201. The POS and Orders Api tests assert **200** for the same shape,
  but their controllers return 201 the same way, so those assertions
  would fail if executed — `dotnet test` has never run in this VM, so
  the mismatch was never caught. The intended convention (per the POS
  test's own comment, "200, not 201") is 200 on replay; the three
  controllers need to return `Ok` on replay, or the convention needs
  to change to 201. See `ReturnsApiTests.cs`
  (`CreateReturn_IdempotencyReplay_And_DuplicateNumber_OverHttp`).
- **Returns owns no stock and no prices.** The stock movement is an
  Inventory matter, driven by the `ReturnReceived` / `ReturnRestocked` /
  `ReturnDisposed` events carrying the lines; the refund amount is
  capped against the returned value the caller declares, because this
  service carries no prices. Until Inventory gains the ReturnReceived /
  ReturnRestocked / ReturnDisposed consumers, a return moves no stock —
  the same gap class as the POS-sale and OrderConfirmed consumers
  already recorded in `POS_EXIT_CHECK.md` §6 and
  `ORDERS_EXIT_CHECK.md` §6. POS marking the original sale RETURNED on
  `ReturnReceived` is likewise a later integration step.
