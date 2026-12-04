# Anaya.Procurement.Tests

Tests for the Procurement microservice (port 5004: suppliers, purchase
orders, goods receipts, supplier invoices, three-way matching, supplier
returns). Built 2026-12-04 to the blueprint-v2 pattern (CQRS +
FluentValidation + JWT auth, SERVICE_BLUEPRINT.md §10): handlers against
hand-written in-memory fake repositories (no Moq), validators one valid +
one invalid case each, Api tests via `WebApplicationFactory<Program>` with
auth enforced.

## What is tested

| File | What it covers | Needs a database? |
|---|---|---|
| `ResultTests.cs` | `Result` / `Result<T>` success and failure, `Errors` codes, `PaginationParams` normalization (page 0 → 1, size 0 → 20, size 500 → 100) — 6 tests | No |
| `DomainTests.cs` | All 8 domain factories — validation cases plus the Id fix: every factory assigns a non-empty Guid, two creates give distinct ids — 80 tests | No |
| `HandlerTests.cs` | All 24 commands + 12 queries against hand-written in-memory fake repositories (no Moq): success, duplicate/conflict, not-found, wrong-state and guarded cases; creates assert the outbox row carries the entity's real id; over-receipt and over-return fail the whole operation — 108 tests. The cases the fakes cannot prove (duplicate PO number → Conflict, which relies on the DB unique constraint) are covered by database-gated tests instead | No |
| `ValidatorTests.cs` | One valid + one invalid case per validator: all 24 command validators and all 12 query validators (get-by-id empty Guid, list paging/status) — 72 tests | No |
| `ProcurementApiTests.cs` | Real API in memory via `WebApplicationFactory<Program>` with auth enforced: `/health` → 200, `/health/ready` → 503 without a database, anonymous → 401, read-only token → 403, full exit-check flow (supplier → PO → approve → submit → GRN → QC → post → invoice → match, then the database outbox rows are checked for the PO/GRN ids), mismatch → 201 with MISMATCH, approve in the wrong state → 400, guarded supplier delete in use → 409, unused delete → 204 — 13 tests, 8 of them database-gated | Partly (see below) |
| `ProcurementDbTests.cs` | Same handlers wired to the real EF Core repositories and a real PostgreSQL database: PO create → outbox row with the real id, duplicate PO number → Conflict, GRN post flows quantities into the PO line (order → RECEIVED), invoice three-way match → MATCHED with variance 0 — 4 tests, all database-gated | Yes |

Total: 283 tests — 271 run with no database, 12 are database-gated.

Database tests are marked `[RequiresPostgres]` and are **skipped, not failed**,
when `PROCUREMENT_TEST_CONNECTION` is not set. Each test run uses a fresh tenant id
(`TestFixture.TenantId`), and the fixture deletes that tenant's rows afterwards,
so runs do not pollute each other. API tests mint their own JWTs with the test
signing key (see `ProcurementApiTests.cs`) — no Identity service or Keycloak needed.

## Run the unit tests (no database needed)

```bash
cd tests/Anaya.Procurement.Tests
dotnet test
```

Database tests will show as skipped.

## Run the database tests

```bash
# 1. Start PostgreSQL 13+ (gen_random_uuid() is built-in from 13).
# 2. Create the database and apply the Procurement schema:
createdb anaya_procurement
psql -d anaya_procurement -f ../../sql/04_procurement.sql

# 3. Point the tests at it (dev-only password — never a real one):
export PROCUREMENT_TEST_CONNECTION="Host=localhost;Database=anaya_procurement;Username=anaya;Password=<redacted>"

# 4. Run:
dotnet test
```

## What is NOT covered here

- **RabbitMQ relay publishing.** `OutboxRelayWorker` reads `outbox_events` and
  publishes to RabbitMQ. There is no Docker/RabbitMQ in CI here, so that path is
  checked by hand instead: run the API, create a PO, then watch the outbox row
  flip from `PENDING` to `PUBLISHED`:
  ```sql
  SELECT event_type, status, published_at
  FROM procurement.outbox_events
  ORDER BY occurred_at DESC LIMIT 5;
  ```
- **Other services' tests.** Each service gets its own test project from the
  same template; only Procurement is covered here.
- **Load, failure-injection and reconciliation tests.** Those belong to the
  per-module test packs in the planning file (Step 5), not to this template.
