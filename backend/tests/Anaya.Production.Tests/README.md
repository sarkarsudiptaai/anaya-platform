# Anaya.Production.Tests

Tests for the Production microservice (port 5005: bills of material, work
centres, work orders, raw-material issues, production receipts, QC
inspections, by-products, scrap records, subcontractors, subcontract
orders, production costs). Built 2026-12-04 to the blueprint-v2 pattern
(CQRS + FluentValidation + JWT auth, SERVICE_BLUEPRINT.md §10): handlers
against hand-written in-memory fake repositories (no Moq), validators one
valid + one invalid case each, Api tests via `WebApplicationFactory<Program>`
with auth enforced.

## What is tested

| File | What it covers | Needs a database? |
|---|---|---|
| `ResultTests.cs` | `Result` / `Result<T>` success and failure, `Errors` codes, `PaginationParams` normalization (page 0 → 1, size 0 → 20, size 500 → 100) — 6 tests | No |
| `DomainTests.cs` | All 12 domain factories — validation cases plus the Id fix: every factory assigns a non-empty Guid, two creates give distinct ids; work-order lifecycle DRAFT → RELEASED → IN_PROGRESS → QC_PENDING → COMPLETED → CLOSED, over-receipt guard, BOM activate/archive, subcontractor and subcontract-order state machines — 51 tests | No |
| `HandlerTests.cs` | All 31 commands + 26 queries against hand-written in-memory fake repositories (no Moq): success, duplicate/conflict, not-found, wrong-state and guarded cases; creates assert the outbox row carries the entity's real id; over-issue of raw materials (scrap allowance included) and over-receipt fail the operation; idempotency-key replay of a work order returns the original without a second row or outbox row — 73 tests. The cases the fakes cannot prove (duplicate BOM version → Conflict, which relies on the DB unique constraint) are covered by database-gated tests instead | No |
| `ValidatorTests.cs` | One valid + one invalid case per validator: all 31 command validators and all 26 query validators (get-by-id empty Guid, list paging/status, nested `Request.*` property names) — 55 test cases | No |
| `ProductionApiTests.cs` | Real API in memory via `WebApplicationFactory<Program>` with auth enforced: `/health` → 200, `/health/ready` → 503 without a database, anonymous → 401, read-only token → 403, invalid BOM body → 400, unknown BOM → 404, full flow (BOM → activate → work order → release → issue materials → submit-for-QC → QC PASS → production receipt → complete, then the wrong-state start → 400 and the receipt's outbox row is checked in the database) — 8 tests, 2 of them database-gated | Partly (see below) |
| `ProductionDbTests.cs` | Same handlers wired to the real EF Core repositories and a real PostgreSQL database: work-order create → outbox row with the real id, duplicate BOM version → Conflict, production receipt posts quantities into the saved work order (QtyProduced 5, status QC_PENDING) with its outbox row, production cost stores WEIGHTED_AVERAGE basis with total = material + labour + overhead — 4 tests, all database-gated | Yes |

Total: 197 tests — 191 run with no database, 6 are database-gated.

Database tests are marked `[RequiresPostgres]` and are **skipped, not failed**,
when `PRODUCTION_TEST_CONNECTION` is not set. Each test run uses a fresh tenant id
(`TestFixture.TenantId`), and the fixture deletes that tenant's rows afterwards,
so runs do not pollute each other. API tests mint their own JWTs with the test
signing key (see `ProductionApiTests.cs`) — no Identity service or Keycloak needed.

## Run the unit tests (no database needed)

```bash
cd tests/Anaya.Production.Tests
dotnet test
```

Database tests will show as skipped.

## Run the database tests

```bash
# 1. Start PostgreSQL 13+ (gen_random_uuid() is built-in from 13).
# 2. Create the database and apply the Production schema:
createdb anaya_production
psql -d anaya_production -f ../../sql/05_production.sql

# 3. Point the tests at it (dev-only password — never a real one):
export PRODUCTION_TEST_CONNECTION="Host=localhost;Database=anaya_production;Username=anaya;Password=<redacted>"

# 4. Run:
dotnet test
```

## What is NOT covered here

- **RabbitMQ relay publishing.** `OutboxRelayWorker` reads `outbox_events` and
  publishes to RabbitMQ. There is no Docker/RabbitMQ in CI here, so that path is
  checked by hand instead: run the API, create a work order, then watch the outbox row
  flip from `PENDING` to `PUBLISHED`:
  ```sql
  SELECT event_type, status, published_at
  FROM production.outbox_events
  ORDER BY occurred_at DESC LIMIT 5;
  ```
- **Other services' tests.** Each service gets its own test project from the
  same template; only Production is covered here.
- **Load, failure-injection and reconciliation tests.** Those belong to the
  per-module test packs in the planning file (Step 5), not to this template.
