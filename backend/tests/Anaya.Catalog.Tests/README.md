# Anaya.Catalog.Tests

Tests for the Catalog microservice template (the first service built from the
Anaya service template, Phase 1 Master Data). Rewritten 2026-12-04 for the
blueprint-v2 alignment (CQRS + FluentValidation + JWT auth): the v1
`SkuServiceTests.cs` was retired with the v1 services — no test in this
project constructs a v1 service class.

## What is tested

| File | What it covers | Needs a database? |
|---|---|---|
| `ResultTests.cs` | `Result` / `Result<T>` success and failure, `Errors` codes, `PaginationParams` normalization (page 0 → 1, size 0 → 20, size 500 → 100) — 6 tests | No |
| `DomainTests.cs` | All 9 domain factories — validation cases plus the spec §2 Id fix: every factory assigns a non-empty Guid (v1 assigned none, so outbox rows carried Guid.Empty), two creates give distinct ids — 30 tests | No |
| `HandlerTests.cs` | All 17 commands + 14 queries against hand-written in-memory fake repositories (no Moq): success, duplicate/conflict, not-found and in-use guard cases; Sku/Category/UoM creates assert the outbox row carries the entity's real id — 67 tests. The one case the fakes cannot prove (duplicate SKU-variant attribute → Conflict, which relies on the DB unique constraint) is covered by a database-gated Api test instead | No |
| `ValidatorTests.cs` | One valid + one invalid case per validator: all 17 command validators and the query validators (get-by-id empty Guid, list paging) — 56 tests | No |
| `CatalogApiTests.cs` | Real API in memory via `WebApplicationFactory<Program>` with auth enforced: `/health` → 200, `/health/ready` → 503 without a database, anonymous → 401, read-only token → 403, full exit-check flow (UoM → category → SKU, then the database outbox row is checked for the SKU's id), duplicate → 409, guarded deletes in use → 409, unused delete → 204, deactivate → 200, duplicate SKU-variant attribute → 409 — 17 tests, 12 of them database-gated | Partly (see below) |

Total: 176 tests — 164 run with no database, 12 are database-gated.

Database tests are marked `[RequiresPostgres]` and are **skipped, not failed**,
when `CATALOG_TEST_CONNECTION` is not set. Each test run uses a fresh tenant id
(`TestFixture.TenantId`), and the fixture deletes that tenant's rows afterwards,
so runs do not pollute each other. API tests mint their own JWTs with the test
signing key (see `CatalogApiTests.cs`) — no Identity service or Keycloak needed.

## Run the unit tests (no database needed)

```bash
cd tests/Anaya.Catalog.Tests
dotnet test
```

Database tests will show as skipped.

## Run the database tests

```bash
# 1. Start PostgreSQL 13+ (gen_random_uuid() is built-in from 13).
# 2. Create the database and apply the Catalog schema:
createdb anaya_catalog
psql -d anaya_catalog -f ../../sql/02_catalog.sql

# 3. Point the tests at it (dev-only password — never a real one):
export CATALOG_TEST_CONNECTION="Host=localhost;Database=anaya_catalog;Username=anaya;Password=<redacted>"

# 4. Run:
dotnet test
```

## What is NOT covered here

- **RabbitMQ relay publishing.** `OutboxRelayWorker` reads `outbox_events` and
  publishes to RabbitMQ. There is no Docker/RabbitMQ in CI here, so that path is
  checked by hand instead: run the API, create a SKU, then watch the outbox row
  flip from `PENDING` to `PUBLISHED`:
  ```sql
  SELECT event_type, status, published_at
  FROM catalog.outbox_events
  ORDER BY occurred_at DESC LIMIT 5;
  ```
- **Other services' tests.** Each service gets its own test project from the
  same template; only Catalog is covered here.
- **Load, failure-injection and reconciliation tests.** Those belong to the
  per-module test packs in the planning file (Step 5), not to this template.
