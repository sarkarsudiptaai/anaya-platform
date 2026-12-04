# Anaya.Integration.Tests

Tests for the Integration service (5017) — registered external systems
and their caller-owned config, outbound webhook subscriptions with
recorded deliveries, and tracked import/export jobs — per
SERVICE_BLUEPRINT.md v2.

## Layout

| File | Tests | What it covers |
| --- | --- | --- |
| `ResultTests.cs` | 7 unit | Shared-Kernel `Result<T>` semantics (success/failure, `ValueOrDefault`, equality, `SuccessReplay`). Copied from Exceptions. |
| `DomainTests.cs` | 54 unit | Every entity factory: valid + each validation failure; Id-fix proof (the outbox aggregate id must equal the entity id, because the id is assigned in the private constructor); the external-system lifecycle (ACTIVE ⇄ INACTIVE — code and system type never change; name and base URL are the only editable fields); the integration config (key is the identity and never changes; value and secret flag are editable; the value is caller-owned text, a secret reference for secrets); the webhook lifecycle (ACTIVE ⇄ INACTIVE; event type and target URL editable); the webhook delivery (PENDING → DELIVERED or FAILED, both terminal — a retry is a NEW delivery row); the import job (PENDING → RUNNING → COMPLETED, or PENDING/RUNNING → FAILED — progress only while RUNNING, processed plus failed never exceed the total once known); the export job (same lifecycle — completing requires a file location). |
| `HandlerTests.cs` | 80 unit | Every command + query (25 commands, 12 queries) against hand-written in-memory fakes; asserts outbox rows carry the real aggregate id, wrong-state → 400, uniqueness/in-use → 409, the system-code and config-key duplicates, the delete guards (system with configs/webhooks, webhook with deliveries), the terminal-delivery rule (mark delivered/failed twice refused), the import/export lifecycle guards, and the list filters for all six aggregates; plus the log-only webhook dispatcher directly — it logs the would-be dispatch and reports it as not delivered, and it never opens an HTTP connection. Integration has no consumers, so there are no consumer facts. |
| `ValidatorTests.cs` | 45 unit | At least one valid + one invalid case per validator (25 commands + 12 queries = 37 validators; a few validators get a second invalid case), asserting the `Request.*` property names FluentValidation reports. |
| `IntegrationDbTests.cs` | 6 DB-gated | Real EF repositories against PostgreSQL: external-system round-trip + outbox row, the full system → config → webhook → delivery → delivered → import → start → progress → complete → export → start → complete flow, the unique constraints enforced by the database (system code per tenant; config key per system per tenant), the tenant filter hiding other tenants' rows, the three in-service FKs (integration_configs.external_system_id → external_systems.id, webhooks.external_system_id → external_systems.id, webhook_deliveries.webhook_id → webhooks.id, all Restrict) enforced by the database, `EfInboxStore` exactly-once (second recording returns false). |
| `IntegrationApiTests.cs` | 14 (6 unit + 8 DB-gated) | WebApplicationFactory with auth enforced: /health 200, /health/ready 503 without a database, anonymous → 401, read-only token → 403, invalid body → 400, the full Integration lifecycle over HTTP (system → config → webhook → record delivery → mark delivered → import job → start → progress → complete → export job → start → complete, with the outbox rows), the system flow (duplicate code 409, update, delete guards, activate/deactivate wrong-state), the webhook flow (mark delivered twice refused, delete with deliveries refused), the delivery flow (mark failed, a retry is a NEW delivery row), the import/export flow (progress over total refused, export complete without a file location refused), the config flow (duplicate key 409, delete frees the system delete), unknown-id 404s on all six aggregates, and the paged list shape. |

Totals: **206 tests** — **192 unit + 14 DB-gated**, counted on disk
(`grep -c '^\s*\[Fact\]'` = 192, `grep -c '^\s*\[RequiresPostgres\]'` = 14;
no `[Theory]`s).

## Running

```powershell
# Unit tests only (no database needed):
dotnet test tests/Anaya.Integration.Tests/Anaya.Integration.Tests.csproj -c Release

# Full suite (needs PostgreSQL with sql/16_integration.sql applied):
$env:INTEGRATION_TEST_CONNECTION = "Host=localhost;Port=5432;Database=anaya_integration;Username=anaya;Password=<redacted>"
dotnet test tests/Anaya.Integration.Tests/Anaya.Integration.Tests.csproj -c Release
```

`RequiresPostgresAttribute` (extends `FactAttribute`) skips the DB-gated
tests when `INTEGRATION_TEST_CONNECTION` is not set, so the unit suite always runs
clean without a database.

SQL schema: `~/workspace/your_files/anaya-backend-framework/sql/16_integration.sql`
(8 tables: `external_systems`, `integration_configs`, `webhooks`,
`webhook_deliveries`, `import_jobs`, `export_jobs`,
`outbox_events`, `inbox_events` — schema `integration`). No EF migrations — the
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
  `integration.read`/`integration.write` perms) — Integration only validates
  Identity's tokens, it never logs anyone in, so no Identity service or
  Keycloak is needed.
- **Integration has no consumers.** It publishes 11 events
  (`ExternalSystemRegistered`, `WebhookRegistered`,
  `WebhookDeliveryRecorded`, `WebhookDeliveryDelivered`,
  `WebhookDeliveryFailed`, `ImportJobStarted`, `ImportJobCompleted`,
  `ImportJobFailed`, `ExportJobStarted`, `ExportJobCompleted`,
  `ExportJobFailed`) and consumes none; the only hosted service is the
  OutboxRelayWorker. `IInboxStore` / `EfInboxStore` exist only because
  Infrastructure implements the interface (the Warehouse lesson) and the
  DB tests prove it records exactly once. No other service consumes these
  events today; they exist for the vendor adapters and the future Python
  analytics layer.
- **No idempotency keys anywhere in this service** — no create carries
  one, so there is no replay path and no `IsReplay` handling (unlike
  Finance's `CreateJournalEntry`). Duplicates are 409s, not replays.
- **External integrations stay as PLACEHOLDERS (Babi's decision
  2026-12-04).** No live vendor call is built here: interfaces + config
  only, vendors configurable, none invented. The webhook dispatcher is a
  swappable interface (`IWebhookDispatcher`) with a log-only default
  (`LogOnlyWebhookDispatcher`) — it logs the would-be dispatch and reports
  it as not delivered, and it never opens an HTTP connection. No handler
  calls the dispatcher yet, deliberately: deliveries are RECORDED through
  this API by whatever runs the dispatch (a future worker), and the outcome
  is reported via mark-delivered / mark-failed. The dispatcher tests assert
  exactly that position — no test calls a live external system.
- **Secrets are references only.** A config value for a secret is a
  reference (e.g. a vault path), never the raw secret value; nothing in
  this service stores or resolves a raw vendor secret.
- **The outbox `OnlyContain(PENDING)` assertion in the Api full-flow
  test** holds only while no RabbitMQ broker is running: if RabbitMQ is
  up on the test machine, the relay flips rows to PUBLISHED on its
  5-second pass and that assertion fails while the service behaves
  correctly (same caveat as Finance's, Customer's, Planning's and
  Exceptions' identical assertions).
- **Solution registration verified:** `dotnet sln list` shows all four
  Integration src projects (Domain, Application, Infrastructure, Api)
  plus this test project — the D+A track did register its projects,
  unlike GST, where the Tests agent had to report the gap.
