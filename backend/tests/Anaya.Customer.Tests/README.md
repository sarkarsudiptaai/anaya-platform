# Anaya.Customer.Tests

Tests for the Customer service (5011) — the retail (B2C) customer master and
the loyalty programme — per SERVICE_BLUEPRINT.md v2.

## Layout

| File | Tests | What it covers |
| --- | --- | --- |
| `ResultTests.cs` | 7 unit | Shared-Kernel `Result<T>` semantics (success/failure, `ValueOrDefault`, equality, `SuccessReplay`). Copied from Returns. |
| `DomainTests.cs` | 46 unit | Every entity factory: valid + each validation failure; Id-fix proof (the outbox aggregate id must equal the entity id, because the id is assigned in the private constructor); the customer lifecycle (ACTIVE ⇄ INACTIVE, guarded delete); the loyalty account lifecycle (one per customer, balance never below zero, earn/redeem/adjust/expire); the tier rule (greatest min_points not exceeding the balance, recomputed after every points change, changing a tier threshold does not retro-tier accounts); the loyalty transaction (append-only, never changes after it is written, EARN positive / REDEEM negative / ADJUST either, never zero); the address rule (exactly one default per customer). |
| `HandlerTests.cs` | 70 unit | Every command + query (17 commands, 9 queries) against hand-written in-memory fakes; asserts outbox rows carry the real aggregate id, wrong-state → 400, uniqueness/in-use → 409, loyalty rules (earn adds points + records a transaction, redemption cannot take the balance below zero, expiry reduces the balance + records a transaction as ADJUST, a transaction never changes after it is written, points on an INACTIVE customer → 400, tier change emits LoyaltyTierChanged alongside the points event). Customer has no idempotency keys and no consumers, so there are no replay or consumer facts. |
| `ValidatorTests.cs` | 26 unit | One fact per validator (17 commands + 9 queries), asserting the `Request.*` property names FluentValidation reports. |
| `CustomerDbTests.cs` | 6 DB-gated | Real EF repositories against PostgreSQL: customer + address round-trip + outbox row, the full create → enroll → earn → redeem → tier → deactivate flow, unique constraints (customer code, one loyalty account per customer), FK enforcement (account/address/transaction need their parent), tenant filter hiding other tenants' rows, `EfInboxStore` exactly-once (second recording returns false). |
| `CustomerApiTests.cs` | 14 (6 unit + 8 DB-gated) | WebApplicationFactory with auth enforced: /health 200, /health/ready 503 without a database, anonymous → 401, read-only token → 403, invalid body → 400, unknown ids → 404, all list/detail endpoints return the paged shape / 200, the full loyalty flow over HTTP (create → tier → enroll → earn (tier up) → redeem (tier down) → expire → adjust → deactivate, with the outbox rows), the address default flow (set-default clears the old default, delete is guarded 409 while an address exists), the tier CRUD flow, duplicate code → 409, second enrolment → 409. |

Totals: **169 tests** — **155 unit + 14 DB-gated**, counted on disk
(`grep -c '^\s*\[Fact\]'` = 155, `grep -c '^\s*\[RequiresPostgres\]'` = 14;
no `[Theory]`s).

## Running

```powershell
# Unit tests only (no database needed):
dotnet test tests/Anaya.Customer.Tests/Anaya.Customer.Tests.csproj -c Release

# Full suite (needs PostgreSQL with sql/11_customer.sql applied):
$env:CUSTOMER_TEST_CONNECTION = "Host=localhost;Port=5432;Database=anaya_customer;Username=anaya;Password=<redacted>"
dotnet test tests/Anaya.Customer.Tests/Anaya.Customer.Tests.csproj -c Release
```

`RequiresPostgresAttribute` (extends `FactAttribute`) skips the DB-gated
tests when `CUSTOMER_TEST_CONNECTION` is not set, so the unit suite always runs
clean without a database.

SQL schema: `~/workspace/your_files/anaya-backend-framework/sql/11_customer.sql`
(7 tables: `customers`, `loyalty_accounts`, `loyalty_transactions`,
`loyalty_tiers`, `customer_addresses`, `outbox_events`, `inbox_events` —
schema `customer`). No EF migrations — the SQL file owns the schema; run it
against the test database before the DB-gated tests.

## Notes

- **No Moq.** Fakes are hand-written in-memory repositories in
  `HandlerTests.cs` (`InMemoryRepository<T>` + `FakeUnitOfWork`).
- **Staging fake.** `InMemoryRepository<T>` stages `Add`ed entities in a
  pending list until `Flush()` (called by `FakeUnitOfWork.SaveChangesAsync`),
  because EF Core queries do not see entities added but not yet saved.
  `Remove` takes effect immediately (EF Core queries exclude Deleted
  entities). `Seed(T)` bypasses staging for test seeds.
- **Api tests mint their own JWTs** (HMAC-SHA256, test signing key,
  `customer.read`/`customer.write` perms) — Customer only validates Identity's
  tokens, it never logs anyone in, so no Identity service or Keycloak is
  needed.
- **Customer has no consumers.** It publishes 6 events
  (`CustomerCreated`, `LoyaltyAccountCreated`, `LoyaltyPointsEarned`,
  `LoyaltyPointsRedeemed`, `LoyaltyPointsAdjusted`, `LoyaltyTierChanged`)
  and consumes none; the only hosted service is the OutboxRelayWorker.
  `IInboxStore` / `EfInboxStore` exist only because Infrastructure implements
  the interface (the Warehouse lesson) and the DB tests prove it records
  exactly once. Points are earned through this API by the till/POS, not by
  consuming a sale event — the earn rule is not in the DDL, so no consumer
  is invented here.
- **Expiry is an ADJUST with a negative delta** — the DDL carries no EXPIRE
  transaction type, so the `expire` endpoint records `TxnType = ADJUST`.
- **No idempotency keys in Customer** — no replay tests; duplicate customer
  code and second enrolment are the 409 cases.
- **The customer master is structure only until Phase 5** (M01 Option B);
  D-3 is deferred — `IdentityKeyType` defaults to PHONE and any non-empty
  value is accepted.
