# Anaya.Planning.Tests

Tests for the Planning service (5014) — sales/OTB/assortment plans,
forecasts and their K47 evaluations, replenishment suggestions, OTB
budgets and assortments — per SERVICE_BLUEPRINT.md v2.

## Layout

| File | Tests | What it covers |
| --- | --- | --- |
| `ResultTests.cs` | 7 unit | Shared-Kernel `Result<T>` semantics (success/failure, `ValueOrDefault`, equality, `SuccessReplay`). Copied from GST. |
| `DomainTests.cs` | 60 unit | Every entity factory: valid + each validation failure; Id-fix proof (the outbox aggregate id must equal the entity id, because the id is assigned in the private constructor); the plan lifecycle (DRAFT → APPROVED, an approved plan is never edited or deleted); the forecast lifecycle (quantities stated by the caller, actuals recorded as sales become known, null clears to unknown); the forecast evaluation (append-only per K47 — WAPE never negative, Bias signed, the caller computes the measures); the replenishment suggestion lifecycle (PENDING → APPROVED / REJECTED → ORDERED, approval is a person and never orders stock by itself); the OTB budget (a planning figure only — spending past the budget is recorded, not refused); the assortment lifecycle (LISTED ⇄ DELISTED, delisting is a status change, not a delete). |
| `HandlerTests.cs` | 79 unit | Every command + query (23 commands, 12 queries) against hand-written in-memory fakes; asserts outbox rows carry the real aggregate id, wrong-state → 400, uniqueness/in-use → 409, the forecast duplicate (SKU + store + period) and the assortment duplicate (store + SKU), the evaluated-forecast guards (update, re-record and delete all refused), the suggestion guards (approve/reject/mark-ordered only from the right state), the OTB guards (no cap, delete only with no spending), the assortment guards (delete only when DELISTED), and the list filters for all six aggregates. Planning has no consumers, so there are no consumer facts. |
| `ValidatorTests.cs` | 35 unit | One fact per validator (23 commands + 12 queries), asserting the `Request.*` property names FluentValidation reports. |
| `PlanningDbTests.cs` | 6 DB-gated | Real EF repositories against PostgreSQL: plan round-trip + outbox row, the full plan → approve → forecast → actual → evaluate → suggestion → approve → mark-ordered flow (K47 on the one row: WAPE 25, Bias 25), unique constraints enforced by the database (forecast per SKU + store + period, assortment per store + SKU), tenant filter hiding other tenants' rows, the one in-service FK (forecast_evaluations.forecast_id → forecasts.id, Restrict) enforced by the database, `EfInboxStore` exactly-once (second recording returns false). |
| `PlanningApiTests.cs` | 14 (6 unit + 8 DB-gated) | WebApplicationFactory with auth enforced: /health 200, /health/ready 503 without a database, anonymous → 401, read-only token → 403, invalid body → 400, the full Planning lifecycle over HTTP (plan → approve → forecast → record actual → evaluate → suggestion → approve with ApprovedBy = the token's sub claim → mark-ordered → OTB budget → record spending past the budget → assortment → delist → relist, with the outbox rows), the plan flow (update, approve, delete guards on an APPROVED plan), the forecast flow (duplicate 409, update, evaluated guards), the suggestion flow (approve, reject, mark-ordered, delete guards), the assortment flow (duplicate 409, delist/relist, delete guards), the OTB flow (update, record spending past the budget, delete guards), unknown-id 404s on all six aggregates, and the paged list shape. |

Totals: **201 tests** — **187 unit + 14 DB-gated**, counted on disk
(`grep -c '^\s*\[Fact\]'` = 187, `grep -c '^\s*\[RequiresPostgres\]'` = 14;
no `[Theory]`s).

## Running

```powershell
# Unit tests only (no database needed):
dotnet test tests/Anaya.Planning.Tests/Anaya.Planning.Tests.csproj -c Release

# Full suite (needs PostgreSQL with sql/14_planning.sql applied):
$env:PLANNING_TEST_CONNECTION = "Host=localhost;Port=5432;Database=anaya_planning;Username=anaya;Password=<redacted>"
dotnet test tests/Anaya.Planning.Tests/Anaya.Planning.Tests.csproj -c Release
```

`RequiresPostgresAttribute` (extends `FactAttribute`) skips the DB-gated
tests when `PLANNING_TEST_CONNECTION` is not set, so the unit suite always runs
clean without a database.

SQL schema: `~/workspace/your_files/anaya-backend-framework/sql/14_planning.sql`
(8 tables: `plans`, `forecasts`, `forecast_evaluations`,
`replenishment_suggestions`, `otb_budgets`, `assortments`,
`outbox_events`, `inbox_events` — schema `planning`). No EF migrations — the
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
  `planning.read`/`planning.write` perms) — Planning only validates
  Identity's tokens, it never logs anyone in, so no Identity service or
  Keycloak is needed.
- **Planning has no consumers.** It publishes 12 events
  (`PlanCreated`, `PlanApproved`, `ForecastRecorded`,
  `ForecastEvaluated`, `ReplenishmentSuggested`,
  `ReplenishmentApproved`, `ReplenishmentRejected`,
  `ReplenishmentOrdered`, `OtbBudgetSet`, `OtbSpendingRecorded`,
  `AssortmentListed`, `AssortmentDelisted`) and consumes none; the only
  hosted service is the OutboxRelayWorker. `IInboxStore` / `EfInboxStore`
  exist only because Infrastructure implements the interface (the
  Warehouse lesson) and the DB tests prove it records exactly once. A
  consumer on POS's `PosSaleCompleted` or Inventory's
  `InventoryStockAdjusted` would need the actuals-aggregation rule (how
  sales are bucketed into per-SKU/store/period actuals and how returns
  are treated), and the DDL carries no such rule, so none is invented
  here.
- **No idempotency keys anywhere in this service** — no create carries
  one, so there is no replay path and no `IsReplay` handling (unlike
  Finance's `CreateJournalEntry`). Duplicates are 409s, not replays.
- **No forecasting model is invented.** A forecast is a quantity the
  caller states; the actual is recorded as the period's sales become
  known. The K47 measures (WAPE and Bias) are computed by the caller and
  recorded as given — the aggregate sums live outside the evaluation row.
- **No replenishment algorithm is invented.** A suggestion is a proposal
  a person approves or rejects; it never orders stock by itself.
  Approval creates a follow-on purchase order elsewhere — this service
  only records that the suggestion was approved, and later that it was
  ordered.
- **OTB is a planning figure only.** The DDL carries no cap and no
  enforcement rule, so spending past the budget is recorded, not
  refused.
- **The outbox `OnlyContain(PENDING)` assertion in the Api full-flow
  test** holds only while no RabbitMQ broker is running: if RabbitMQ is
  up on the test machine, the relay flips rows to PUBLISHED on its
  5-second pass and that assertion fails while the service behaves
  correctly (same caveat as Finance's and Customer's identical
  assertions).
- **Solution registration verified:** `dotnet sln list` shows all four
  Planning src projects (Domain, Application, Infrastructure, Api) plus
  this test project — the D+A track did register its projects, unlike
  GST, where the Tests agent had to report the gap.
