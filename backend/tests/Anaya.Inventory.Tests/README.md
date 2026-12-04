# Anaya.Inventory.Tests

Tests for the Inventory microservice (port 5006: batches, ledger, stock
balances and ATP, reservations, allocations, adjustments, cycle counts,
reason codes, plus the three event consumers — ProcurementGoodsReceived,
ProductionReceiptPosted, ProductionRawMaterialIssued). Built 2026-12-04 to
the blueprint-v2 pattern (CQRS + FluentValidation + JWT auth,
SERVICE_BLUEPRINT.md §10): handlers against hand-written in-memory fake
repositories (no Moq), validators one valid + one invalid case each, Api
tests via `WebApplicationFactory<Program>` with auth enforced.

## What is tested

| File | What it covers | Needs a database? |
|---|---|---|
| `ResultTests.cs` | `Result` / `Result<T>` success and failure, `Errors` codes, `PaginationParams` normalization (page 0 → 1, size 0 → 20, size 500 → 100) — 6 tests | No |
| `DomainTests.cs` | All 9 domain factories — validation cases plus the Id fix: every factory assigns a non-empty Guid, two creates give distinct ids; ATP formula cases (Physical − Reserved − Allocated − Quarantine; worked example 28 − 5 − 3 − 2 = 18) — 51 tests | No |
| `HandlerTests.cs` | All 28 commands + 18 queries + 3 consumers against hand-written in-memory fake repositories (no Moq): success, duplicate/conflict, not-found, wrong-state and guarded cases; creates assert the outbox row carries the entity's real id (the Catalog v1 Guid.Empty bug must not recur); over-reservation beyond ATP and over-issue fail the operation; idempotency-key replay of a transfer returns the original without a second movement or outbox row; each consumer redelivery is a no-op via the inbox store — 61 tests. Two in-memory-only caveats, documented in the file: `AvailableQty` / `VarianceQty` are database-generated columns (0 in memory — the formula is proven instead, the columns by the database-gated tests), and handlers mutate entities in memory before a failure return, so a test never asserts an entity's status after a failed call | No |
| `ValidatorTests.cs` | One valid + one invalid case per validator: all 27 command validators and all 18 query validators (get-by-id empty Guid, list paging/status, nested `Request.*` property names). ExpireReservationsCommand deliberately has no validator class — the sweep takes no input — 45 tests | No |
| `InventoryApiTests.cs` | Real API in memory via `WebApplicationFactory<Program>` with auth enforced: `/health` → 200, `/health/ready` → 503 without a database, anonymous → 401, read-only token → 403, invalid reservation body → 400, unknown balance → 404, full flow (seed 28 → reserve 5 → ATP 23 → allocate 3 → approve → complete → transfer 4 → balance 21/16 → cycle count 21→20 → post → balance 20/15, then the wrong-state post → 400, over-reservation → 400, and the outbox rows are checked in the database), adjustment flow (DRAFT → PENDING_APPROVAL → APPROVED → POSTED, physical 10 → 8) — 9 tests, 3 of them database-gated | Partly (see below) |
| `InventoryDbTests.cs` | Same handlers wired to the real EF Core repositories and a real PostgreSQL database: stock receipt → ledger IN row + balance with the generated `available_qty` column reading 10; ATP through real repositories (28 − 5 − 3 − 2 = 18, both the `Available()` formula and the generated column); each of the three consumers recorded exactly once in `inbox_events` (one row, status PROCESSED, second call a no-op) — ProcurementGoodsReceived posts two GRN lines with two `InventoryStockReceived` outbox rows, ProductionReceiptPosted posts the finished goods, ProductionRawMaterialIssued decrements raw stock with no outbox event; the event tenant (not the ambient provider) stamps the consumer's rows — 6 tests, all database-gated | Yes |

Total: 178 tests — 169 run with no database, 9 are database-gated.

Database tests are marked `[RequiresPostgres]` and are **skipped, not failed**,
when `INVENTORY_TEST_CONNECTION` is not set. Each test run uses a fresh tenant id
(`TestFixture.TenantId`), and the fixture deletes that tenant's rows afterwards,
so runs do not pollute each other. API tests mint their own JWTs with the test
signing key (see `InventoryApiTests.cs`) — no Identity service or Keycloak needed.

## Run the unit tests (no database needed)

```bash
cd tests/Anaya.Inventory.Tests
dotnet test
```

Database tests will show as skipped.

## Run the database tests

```bash
# 1. Start PostgreSQL 13+ (gen_random_uuid() is built-in from 13).
# 2. Create the database and apply the Inventory schema:
createdb anaya_inventory
psql -d anaya_inventory -f ../../sql/06_inventory.sql

# 3. Point the tests at it (dev-only password — never a real one):
export INVENTORY_TEST_CONNECTION="Host=localhost;Database=anaya_inventory;Username=anaya;Password=<redacted>"

# 4. Run:
dotnet test
```

## What is NOT covered here

- **RabbitMQ relay publishing.** `OutboxRelayWorker` reads `outbox_events` and
  publishes to RabbitMQ, and the three consumer workers read from the
  `anaya.events` exchange. There is no Docker/RabbitMQ in CI here, so those
  paths are checked by hand instead: run the API, post a GRN through the
  consumer (or a transfer over HTTP), then watch the outbox row flip from
  `PENDING` to `PUBLISHED`:
  ```sql
  SELECT event_type, status, published_at
  FROM inventory.outbox_events
  ORDER BY occurred_at DESC LIMIT 5;
  ```
- **Other services' tests.** Each service gets its own test project from the
  same template; only Inventory is covered here.
- **Load, failure-injection and reconciliation tests.** Those belong to the
  per-module test packs in the planning file (Step 5), not to this template.
