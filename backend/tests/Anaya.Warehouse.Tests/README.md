# Anaya.Warehouse.Tests

Tests for the Warehouse service (port 5007), following
`SERVICE_BLUEPRINT.md` v2 and copied from the Inventory (5006) test
patterns: xUnit 2.9.2, FluentAssertions 6.12.0, **no Moq** — hand-written
in-memory fakes. The schema is
`~/workspace/your_files/anaya-backend-framework/sql/07_warehouse.sql`
(10 tables, schema `warehouse`), run by Babi — never by EF migrations.

## Test counts — 173 total (163 unit + 10 DB-gated)

| File | Tests | Covers |
| --- | --- | --- |
| `DomainTests.cs` | 46 `[Fact]` | Every entity factory (valid + each validation failure), Id-fix proof (outbox aggregate_id = entity id), putaway/pick/transfer lifecycles and wrong-state transitions |
| `HandlerTests.cs` | 69 `[Fact]` | All 23 commands + 13 queries against in-memory fakes; outbox rows carry the real aggregate id; wrong-state → 400; uniqueness/in-use → 409; idempotency replay returns the original document |
| `ValidatorTests.cs` | 36 `[Fact]` | One fact per validator (23 command + 13 query), asserting the `Request.*` property names |
| `ResultTests.cs` | 6 `[Fact]` | Shared-Kernel `Result<T>` behaviour (copied from Inventory, namespace changed) |
| `WarehouseDbTests.cs` | 7 `[RequiresPostgres]` | Real EF repos against PostgreSQL: warehouse round-trip + outbox row, full putaway → pick → transfer flow, warehouse-code / transfer-number / idempotency-key unique constraints, FK enforcement, tenant filter, `EfInboxStore` exactly-once |
| `WarehouseApiTests.cs` | 6 `[Fact]` + 3 `[RequiresPostgres]` | WebApplicationFactory: /health 200, /health/ready 503 without DB, anonymous → 401, read-only → 403, invalid body → 400, unknown id → 404, full end-to-end flow over HTTP, delete guards → 409 |

Warehouse has **no event consumers** — it publishes only
(`WarehouseCreated`, `WarehousePutawayCompleted`,
`WarehousePickCompleted`, `WarehouseStockTransferDispatched`,
`WarehouseStockTransferReceived`). There is no consumer test because
there is nothing to consume; the exactly-once inbox store is still
proven by the DB tests (it is the shared pattern every consumer
service reuses).

## Running

`dotnet test` cannot run in this VM (vstest's testhost never connects —
the sandbox redirects .NET localhost TCP to the egress proxy). Run it
on Babi's machine, from the template root:

```powershell
dotnet test tests/Anaya.Warehouse.Tests/Anaya.Warehouse.Tests.csproj -c Release
```

Without a database, the 163 unit tests run and the 10 DB-gated tests
skip (they are `[RequiresPostgres]`, which is a `FactAttribute` that
skips when the connection string is unset).

For the DB-gated tests, point the connection string at a PostgreSQL
database with `sql/07_warehouse.sql` already applied:

```powershell
$env:WAREHOUSE_TEST_CONNECTION = "Host=localhost;Port=5432;Database=anaya_warehouse;Username=anaya;Password=<redacted>"
dotnet test tests/Anaya.Warehouse.Tests/Anaya.Warehouse.Tests.csproj -c Release
```

The DB tests use a fresh tenant id per run (`TestFixture.TenantId`)
and clean up their own rows (FK-safe order, tenant-scoped). They do
not drop tables and do not touch other tenants' rows.

## Notes

- **In-memory caveat (HandlerTests):** `ReceiveStockTransfer` records
  `QtyReceived` line by line, so a later line's failure leaves earlier
  lines mutated in the fake. Tests must not assert line state after a
  failed multi-line receive. (The real handler runs inside one
  `SaveChangesAsync`, so a failure rolls the whole receive back.)
- **Single-line over-receipt:** `RecordReceived` validates before
  assigning, so a failed single-line receipt leaves `QtyReceived` at 0
  — the handler test asserts that.
- **Api tests mint their own JWTs** (HMAC-SHA256, sub + tenant_id +
  email + repeated `perm` claims) with the test signing key the factory
  configures the Api to validate — the same shape Identity issues.
  Warehouse only validates tokens; it never logs anyone in.
- **Verified endpoint surface** (routes, status codes, camelCase
  request/response bodies) is documented at the top of
  `WarehouseApiTests.cs` — those bodies are the source for the exit
  check.
- Verified here by compile only: `dotnet build` of the test project,
  Release, **0 warnings 0 errors**; whole-solution build 0 errors
  (4 pre-existing NU1900 offline-NuGet warnings on Pricing, not code
  warnings). `dotnet test` was never run here.
