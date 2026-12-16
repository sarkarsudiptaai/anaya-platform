# Anaya Service Template

Framework-first, Step 3 of the Anaya platform plan: one service template, proven
end-to-end with one module, before any business module is built. Catalog is that
first module — Master Data, Phase 1, port 5002, database `anaya_catalog`.

Target framework: **net8.0** everywhere (`global.json` sets SDK 8.0.400 as the minimum, rollForward latestMajor — see BUILD_NOTES.md 2026-11-20; a machine with SDK 8.0.4xx installed and a crashing newer SDK should pin latestFeature locally instead, see MACHINE_UNBLOCK_CHECKLIST.md).
No external packages except where a service's own brief lists them. The two shared
projects are dependency-free on purpose.

## Layout

```
global.json
Anaya.sln                      # created at verification; not part of this scaffolding
src/
  Shared/
    Anaya.Shared.Kernel/       # Result<T>, Error, Errors, PagedResult, Outbox/Inbox, ITenantProvider
    Anaya.Shared.Contracts/    # Event contracts (records) — CatalogSkuCreated, ...
  Services/
    Catalog/
      Anaya.Catalog.Api/       # Minimal API, Program.cs, appsettings, Dockerfile
      Anaya.Catalog.Application/
      Anaya.Catalog.Domain/
      Anaya.Catalog.Infrastructure/   # EF Core, outbox writer, repositories
  Workers/
    OutboxRelay.Worker/        # outbox_events -> RabbitMQ
    ReportingSync.Worker/      # Postgres events -> MongoDB reporting collections
docker/
  docker-compose.yml           # postgres 16, rabbitmq, redis, catalog-api
```

## Run Catalog locally

```bash
# 1. Schema first — Babi manages it from the SQL files (never EF migrations):
#    bundled in this template under sql/ (verbatim copies of the framework files):
psql -d anaya_catalog -f sql/02_catalog.sql

# 2. Locally, without Docker:
dotnet run --project src/Services/Catalog/Anaya.Catalog.Api

# 3. Or the whole local stack:
docker compose -f docker/docker-compose.yml up --build
# Catalog API on http://localhost:5002, RabbitMQ console on http://localhost:15672
```

## Clone the template for a new service

1. Copy `src/Services/Catalog` to `src/Services/<New>` and rename the four projects
   (`Anaya.<New>.Api/.Application/.Domain/.Infrastructure`) and their namespaces.
2. Rename the DbContext and point it at the new service's schema (e.g. `pricing`) and
   its own connection string (`ConnectionStrings__<New>`).
3. Point the service at its SQL file (`../anaya-backend-framework/sql/<nn>_<new>.sql`)
   and run it against its own database (`anaya_<new>`) — one database per service.
4. Register the service in `Program.cs` (DbContext, repositories, outbox writer,
   tenant provider, health checks) and give it the next port (5003, 5004, …).
5. Add the project to `Anaya.sln` and, for local runs, a service block in
   `docker/docker-compose.yml` (same pattern as `catalog-api`).
6. Add the service's event contracts to `Anaya.Shared.Contracts` if other services
   need to consume them.

## Rules (non-negotiable)

- **No EF migrations.** Schema is managed from the SQL files in
  `anaya-backend-framework/sql/`. The DbContext maps to what the SQL created.
- **No cross-service foreign keys and no DbContext references between services.**
  A service owns its own database; anything it needs from another service arrives
  as an event or a read API call. Cross-service references are plain uuid columns.
- **Outbox for cross-service changes.** A write that other services must know about
  writes its row and an `outbox_events` row in the same transaction; the relay worker
  publishes it to RabbitMQ. Consumers record it in `inbox_events` and process it once.
- **Synchronous calls only where the user waits:** price, tax, availability (ATP),
  payment authorisation. Everything else is an event.
- **Inventory ledger carries quantities only; finance carries money only.**
  Reversal, never edit, for posted documents.
- **AI never posts directly.** An AI recommendation needs a human approval row;
  approval creates a follow-on document only.

## Exit check

Catalog is the dummy module through the full path: SQL schema applied, service
running, one SKU created end-to-end (API → database → outbox → RabbitMQ → inbox
of a consumer), health checks green. Only when that path is proven does the next
business module start from this template.

## Identity service (port 5001)

Identity is the reference implementation of the framework guidelines v2 — see
[SERVICE_BLUEPRINT.md](SERVICE_BLUEPRINT.md). It owns tenants, organisations,
regions, stores, registers, users, roles, permissions and approval limits, and
it mints the JWTs every other service validates locally (OAuth via an
external provider — no passwords stored — plus platform JWTs, no
per-request call back to Identity).

Run it (from the template root, after running `sql/01_identity.sql` and
`sql/01b_identity_auth.sql` against `anaya_identity`):

```
dotnet run --project src/Services/Identity/Anaya.Identity.Api --launch-profile http
# Swagger: http://localhost:5001/swagger
```

`POST /api/tenants` is the signup endpoint (anonymous): it creates the tenant,
its organisation, the four standard roles with the 38-code permission catalog,
and the first admin user. `POST /api/auth/login` (OAuth authorization code +
redirect URI, or a provider ID token) returns the access +
refresh token pair. The `Jwt:SigningKey` in `appsettings.Development.json` is
a DEV ONLY placeholder; a real deployment takes it from environment/config,
and the service fails fast at startup without a key of at least 32 chars.

Note: Catalog alignment to the blueprint (template v2) comes next — Catalog
still runs its v1 shape (services, no CQRS, minimal-API endpoints) and
Babi's exit check on it still stands.
