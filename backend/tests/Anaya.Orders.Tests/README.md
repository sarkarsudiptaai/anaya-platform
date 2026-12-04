# Anaya.Orders.Tests

Tests for the Orders service (5009) — channels, B2B customers, orders,
credit checks, fulfilments and deliveries — per SERVICE_BLUEPRINT.md v2.

## Layout

| File | Tests | What it covers |
| --- | --- | --- |
| `ResultTests.cs` | 6 unit | Shared-Kernel `Result<T>` semantics (success/failure, `ValueOrDefault`, equality). Copied from POS. |
| `DomainTests.cs` | 96 unit | Every entity factory: valid + each validation failure; Id-fix proof (the outbox aggregate id must equal the entity id, because the id is assigned in the private constructor); the order lifecycle (DRAFT → CONFIRMED → ALLOCATED → PICKED → PACKED → DISPATCHED → DELIVERED → CLOSED, CANCELLED from DRAFT/CONFIRMED/ALLOCATED) and wrong-state transitions; fulfilment lifecycle (DRAFT → PICKED → PACKED → DISPATCHED → DELIVERED, CANCELLED from DRAFT/PICKED/PACKED); delivery lifecycle (CREATED → IN_TRANSIT → DELIVERED, FAILED from CREATED/IN_TRANSIT); B2B customer block/unblock and credit reserve/release; credit-check result rules; order-line allocate/fulfil. |
| `HandlerTests.cs` | 109 unit | Every command + query (32 commands, 14 queries) against hand-written in-memory fakes; asserts outbox rows carry the real aggregate id, wrong-state → 400, uniqueness/in-use → 409, idempotency replay returns the original document, order rules (credit check before B2B confirmation, blocked customer cannot confirm, latest credit check wins, the reserve race window between two orders sharing one limit, fulfilment needs a confirmed/allocated order, delivery needs a dispatched fulfilment), the over-fulfilment guard (split fulfilments, cancelled fulfilments plan nothing), delivery completion marking the fulfilment delivered, and the delete guards (channel/customer with orders or credit checks → 409). |
| `ValidatorTests.cs` | 46 unit | One fact per validator (32 commands + 14 queries), asserting the `Request.*` property names FluentValidation reports. |
| `OrdersDbTests.cs` | 7 DB-gated | Real EF repositories against PostgreSQL: channel + B2B customer round-trips + outbox rows, the full channel → customer → order → credit check → confirm → allocate → fulfil → dispatch → deliver → close flow, unique constraints (channel code globally, order number, idempotency key), FK enforcement (order needs a channel, order line needs an order, fulfilment line needs a fulfilment), tenant filter hiding other tenants' rows, `EfInboxStore` exactly-once (second recording returns false). |
| `OrdersApiTests.cs` | 15 (6 unit + 9 DB-gated) | WebApplicationFactory with auth enforced: /health 200, /health/ready 503 without a database, anonymous → 401, read-only token → 403, invalid body → 400, unknown ids → 404, all six list endpoints return the paged shape, the full lifecycle over HTTP (channel → customer → order → line → credit check → confirm → allocate → fulfilment → dispatch → delivery → delivered → close, with the outbox rows), idempotency replay (200, original order) + duplicate order number (409), cancel releasing credit over HTTP, over-fulfilment dispatch → 400 over HTTP, delete guards (409 when referenced, 204 when unused), blocked customer holding the confirm at the gate. |

Totals: **279 tests** — **263 unit + 16 DB-gated**, counted on disk
(`grep -c '^\s*\[Fact\]'` = 263, `grep -c '^\s*\[RequiresPostgres\]'` = 16;
no `[Theory]`s).

## Running

```powershell
# Unit tests only (no database needed):
dotnet test tests/Anaya.Orders.Tests/Anaya.Orders.Tests.csproj -c Release

# Full suite (needs PostgreSQL with sql/09_orders.sql applied):
$env:ORDERS_TEST_CONNECTION = "Host=localhost;Port=5432;Database=anaya_orders;Username=anaya;Password=<redacted>"
dotnet test tests/Anaya.Orders.Tests/Anaya.Orders.Tests.csproj -c Release
```

`RequiresPostgresAttribute` (extends `FactAttribute`) skips the DB-gated
tests when `ORDERS_TEST_CONNECTION` is not set, so the unit suite always runs
clean without a database.

SQL schema: `~/workspace/your_files/anaya-backend-framework/sql/09_orders.sql`
(10 tables: `channels`, `b2b_customers`, `orders`, `order_lines`,
`credit_checks`, `fulfilments`, `fulfilment_lines`, `deliveries`,
`outbox_events`, `inbox_events` — schema `orders`). No EF migrations — the
SQL file owns the schema; run it against the test database before the
DB-gated tests.

## Notes

- **No Moq.** Fakes are hand-written in-memory repositories in
  `HandlerTests.cs` (`InMemoryRepository<T>` + `FakeUnitOfWork`).
- **Staging fake.** `InMemoryRepository<T>` stages `Add`ed entities in a
  pending list until `Flush()` (called by `FakeUnitOfWork.SaveChangesAsync`),
  because EF Core queries do not see entities added but not yet saved.
  `AddOrderLine` relies on this: it adds the line, lists the order's
  lines, then adds the new line to the list before recalculating — a naive
  immediately-visible fake would double-count the new line. `Remove`
  takes effect immediately (EF Core queries exclude Deleted entities).
  `Seed(T)` bypasses staging for test seeds.
- **Api tests mint their own JWTs** (HMAC-SHA256, test signing key,
  `orders.read`/`orders.write` perms) — Orders only validates Identity's
  tokens, it never logs anyone in, so no Identity service or Keycloak is
  needed.
- **Orders has no consumers.** It publishes 7 events
  (`ChannelCreated`, `B2bCustomerCreated`, `OrderCreditChecked`,
  `OrderConfirmed`, `OrderCancelled`, `OrderFulfilmentDispatched`,
  `OrderDelivered`) and consumes none; the only hosted service is the
  OutboxRelayWorker. `IInboxStore` / `EfInboxStore` exist only because
  Infrastructure implements the interface (the Warehouse lesson) and the
  DB tests prove it records exactly once — it stays in place for the
  first consumer this service gets.
- **Known in-memory caveat** (same shape as POS's
  MarkOfflineSyncConflict): `MarkDeliveryDelivered` marks the delivery
  DELIVERED before looking up its fulfilment, so a missing fulfilment
  leaves the delivery delivered in memory. Tests never assert delivery
  state after a failed mark-delivered.
- **Credit-check ordering:** `ConfirmOrder` picks the latest check by
  `CheckedAt`, then `Id`. Tests that seed two checks sleep 2ms between
  them to make the ordering deterministic instead of relying on clock
  ticks.
- **Orders owns no stock.** The stock reservation on confirm and the
  reservation consumption on dispatch are Inventory API calls the
  handlers make, driven by the `OrderConfirmed` /
  `OrderFulfilmentDispatched` events carrying the lines — the same shape
  as POS's `PosSaleCompleted`. Until Inventory gains the
  `OrderConfirmed` consumer, a confirmed order reserves nothing (the
  follow-up recorded in POS_EXIT_CHECK.md §6 covers POS sales; the same
  gap applies to orders).
