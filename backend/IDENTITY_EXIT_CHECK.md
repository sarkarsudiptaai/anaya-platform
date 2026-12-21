# Identity — Exit Check (prove the service end-to-end)

Prepared 2026-11-21 for the Identity service (port 5001) in
`~/workspace/your_files/anaya-service-template/`, built to
`SERVICE_BLUEPRINT.md` (framework guidelines v2).
Babi runs this on his own machine — there is no PostgreSQL, RabbitMQ or Docker
in Rio's environment, so none of this was run live here.

## Read this first — two honest limits

1. **`dotnet build Anaya.sln` currently FAILS — not because of Identity.**
   During this build a Pricing service appeared in the template folder (not
   built by Rio, not in the agreed service order). Correction: it fails with
   exactly **1 error** (CS0234 — a bad `using` in
   `GetEffectivePriceHandler.cs`, line 1), not 26; the 26 count was taken
   while its files were still being written. Pricing is in fact built to the
   blueprint-v2 pattern (MediatR, FluentValidation, repository interfaces,
   CatalogSkuCreated consumer). Six small edits repair it — verified in a
   scratch copy, not yet applied to the real tree. Until Babi decides
   (apply the edits, remove Pricing from the solution, or leave it), build
   the Identity and Catalog projects directly, as below — they are green.
   Do not "fix" Identity to make the solution build; the breakage is in
   Pricing.
2. **Login needs Keycloak configured.** Identity stores no passwords
   (Babi's decision, 2026-11-21). Sign-in is delegated to Keycloak
   (provider pick, Babi, 2026-11-21) — `OAuth:*` is still empty in both
   appsettings files. The login *logic* is proven by the tests (fake
   provider); a real login needs Step 4 below (`KEYCLOAK_SETUP.md`).

## What "pass" means

Pass = all of 1–5 below:

1. `01_identity.sql` + `01b_identity_auth.sql` applied: 16 tables in
   `anaya_identity` (14 + `user_identities` + `refresh_tokens`, and
   `permissions.code` unique per tenant).
2. `dotnet test` in `tests/Anaya.Identity.Tests`: 49 unit tests pass,
   3 database tests pass (not skipped).
3. API running: `GET /health` → 200, `GET /health/ready` → 200.
4. One tenant created through the API (signup), with 4 roles, 38 permissions
   and the first admin user visible in the database, plus one
   `IdentityTenantCreated` outbox row.
5. OAuth configured (Step 4): a real login returns an access + refresh token
   pair, and the access token authorises an authenticated endpoint
   (`GET /api/permissions` → 200; without a token → 401).

## Runtime note — .NET 8 runtime (same as the Catalog check)

The projects target net8.0, and `global.json` now uses
`"rollForward": "latestMajor"` so the .NET 10 SDK builds them. Running still
needs a **.NET 8 runtime** (ASP.NET Core Runtime 8.0.x) — install it
side-by-side, or run with `DOTNET_ROLL_FORWARD=Major` (runs the net8.0 build
on the .NET 10 runtime; test before relying on it). If the API aborts at
startup with "Jwt:SigningKey is not configured", you ran it from the wrong
folder — run from the Api project folder (or `dotnet run --project ...`) so
`appsettings.Development.json` (DEV ONLY placeholder key) is found.

## Path A — Docker (recommended, ~10 minutes)

Schema files are bundled in this zip under `sql/` — a fresh extraction runs
standalone, no framework folder alongside needed. They are verbatim copies of
`anaya-backend-framework/sql/01_identity.sql` and `01b_identity_auth.sql`.

```bash
cd anaya-service-template
# Schema is NOT run by docker-compose. Run it once, against the container's
# Postgres (dev credentials are in docker/docker-compose.yml):
docker compose -f docker/docker-compose.yml up -d postgres-identity rabbitmq redis
psql -h localhost -p 5433 -U anaya -d anaya_identity -f sql/01_identity.sql
psql -h localhost -p 5433 -U anaya -d anaya_identity -f sql/01b_identity_auth.sql
# Expect: 16 tables. Check with:
#   SELECT count(*) FROM information_schema.tables
#    WHERE table_schema NOT IN ('pg_catalog','information_schema');
docker compose -f docker/docker-compose.yml up -d --build identity-api
curl http://localhost:5001/health/ready   # expect 200 once Postgres answers
```

## Path B — Local Postgres, no Docker

```bash
createdb anaya_identity
psql -d anaya_identity -f sql/01_identity.sql
psql -d anaya_identity -f sql/01b_identity_auth.sql
# Point the API at YOUR Postgres (do not use the placeholder credentials in
# appsettings.json). Bash:
export ConnectionStrings__Identity="Host=localhost;Database=anaya_identity;Username=<you>;Password=<yours>"
# PowerShell: $env:ConnectionStrings__Identity="Host=localhost;Database=anaya_identity;Username=<you>;Password=<yours>"
dotnet run --project src/Services/Identity/Anaya.Identity.Api
# In a second terminal: curl http://localhost:5001/health/ready  # expect 200
```

RabbitMQ and Redis are optional on this path: with no broker the relay
retries forever without crashing the API, and with no Redis string the cache
falls back to in-memory. The outbox row will stay `PENDING` until a broker
is up — that is expected, not a failure.

## Step 1 — Tests (proves the handlers, validators and login logic)

```bash
cd tests/Anaya.Identity.Tests
# Bash:
export IDENTITY_TEST_CONNECTION="Host=localhost;Database=anaya_identity;Username=<you>;Password=<yours>"
# PowerShell: $env:IDENTITY_TEST_CONNECTION="Host=localhost;Database=anaya_identity;Username=<you>;Password=<yours>"
dotnet test
```

Expect: 49 unit tests pass; the 3 database tests pass (they skip, not fail,
if the connection string is missing — a skip here means the string was not
picked up, so re-check the export). The database tests cover the full flow
(tenant → OAuth login with a stubbed provider → create role → assign role →
refresh → logout → refresh revoked → 401), unknown-identity login → 401, and
duplicate tenant code → 409. The login cases use a fake
`IExternalAuthProvider` — no real OAuth provider is called.

## Step 2 — Create one tenant through the API (signup)

Easiest is Swagger: http://localhost:5001/swagger — `POST /api/tenants`
(anonymous, no token needed):

```json
{"code":"ANAYA","name":"Anaya Living","subdomain":"anaya","legalName":"Anaya Living Pvt Ltd","gstin":null,"pan":null,"adminEmail":"admin@anaya.example","adminFullName":"Anaya Admin"}
```

Expect 201 with the tenant (status `TRIAL` — new tenants default to TRIAL).
No password is asked for, and none is stored: the admin signs in with OAuth
afterwards, and the provider subject links to this admin user on first login
by email match.

## Step 3 — Verify in the database (the proof)

```sql
-- the tenant, its organisation and the admin user landed
SELECT code, name, status FROM identity.tenants WHERE code = 'ANAYA';
SELECT email, status FROM identity.users WHERE email = 'admin@anaya.example';
-- 4 standard roles and the 38-code permission catalog were seeded
SELECT count(*) FROM identity.roles;        -- expect 4
SELECT count(*) FROM identity.permissions;  -- expect 38
SELECT code FROM identity.roles ORDER BY code;
-- the outbox event was written in the same transaction, then published
SELECT event_type, status, published_at FROM identity.outbox_events
 ORDER BY occurred_at DESC LIMIT 5;
```

Expect: one `IdentityTenantCreated` row. `status = PUBLISHED` within ~5
seconds if RabbitMQ is up (the relay polls every 5s); `PENDING` if no broker
is running — start the broker (Path A) and watch it flip to `PUBLISHED`.
No queue is bound to `anaya.events` yet, so an unrouted message there is
expected — there is no consumer service yet. (The first real consumer of
`IdentityUserCreated` will be the service that needs to know about new users;
none is built yet.)

## Step 4 — Configure Keycloak and log in for real

Provider is **Keycloak** (Babi's pick, 2026-11-21). Full setup:
`KEYCLOAK_SETUP.md` in the template folder — start Keycloak
(`docker compose -f docker/docker-compose.yml up -d keycloak`), create
realm `anaya`, create confidential client `anaya-web` (standard flow, no
PKCE), create the Keycloak user with the same email as the Identity admin.
Then set the config — secret from environment only, never in a file:

```bash
# Bash:
export OAuth__Provider="keycloak"
export OAuth__Authority="http://localhost:8080/realms/anaya"
export OAuth__ClientId="anaya-web"
export OAuth__ClientSecret="<secret from the client's Credentials tab>"
# PowerShell: $env:OAuth__Provider="keycloak"; $env:OAuth__Authority="http://localhost:8080/realms/anaya"
# $env:OAuth__ClientId="anaya-web"; $env:OAuth__ClientSecret="<secret>"
```

Restart the API after setting these, and run it from the host
(`dotnet run --project src/Services/Identity/Anaya.Identity.Api`) for the
login step — the guide explains why (API and browser must reach Keycloak
at the same host).

3. Sign in through Keycloak (authorization-code flow — the guide has a
   browser URL that works with no frontend yet) and `POST /api/auth/login`
   with `{"authorizationCode":"<code>","redirectUri":"http://localhost:3000/auth/callback"}`.
   The redirect URI must be an absolute http(s) URI and must match one of
   the client's Valid Redirect URIs. Alternatively post
   `{"idToken":"<token>"}`.
4. Expect 200 with `{ accessToken, refreshToken, expiresInSeconds, userId,
   tenantId, roles, permissions }` — the admin's roles should contain `OWNER`.
   Then:
   ```bash
   curl -H "Authorization: Bearer <accessToken>" http://localhost:5001/api/permissions
   # expect 200; without the header expect 401
   ```
5. If the provider returns an email with no account here, login returns 401
   "No account for this email — ask your administrator." There is no
   auto-provisioning in v1: create the user first (`POST /api/users`, needs
   `identity.users.manage`), then they sign in and the subject links by
   email match.

## If anything fails — paste this back to Rio

- The step number above, the exact command you ran, and the full error text.
- `SELECT version();` (PostgreSQL version) and `dotnet --version`.
- Whether the failure is before or after Keycloak's own sign-in page
  (Step 4), and what the Keycloak discovery check in `KEYCLOAK_SETUP.md`
  Step 6 returns.
- Do not edit the SQL or the code to work around it first — a fix may belong
  in the conventions/template, so all future services stay consistent.

## After this passes

The next step in the blueprint order (§11) is **Catalog alignment to the
blueprint (template v2)** — Catalog moves from its v1 shape (services,
minimal-API endpoints, no CQRS) to the Identity pattern (CQRS, controllers,
repository + unit of work, validation pipeline), and the Catalog exit check
is re-run against v2. Only then does **Pricing (5003)** start, as the first
real consumer of `CatalogSkuCreated`. The Pricing files currently sitting in
the template are a near-complete service built to the blueprint pattern; the
solution builds once 6 small edits are applied (decision pending with Babi),
and its tests still need running on his machine — no Pricing exit check has
been written yet.

## Slice 3 update — granular POS permissions + store claims (2026-12-19)

- Permission catalog 38 → 53: added `pos.sell`, `pos.day.open`,
  `pos.day.close`, `pos.day.close.override`, `pos.day.reopen`, `pos.void`,
  `pos.void.approve`, `pos.discount.override`, `pos.refund`, `pos.drawer`,
  `pos.reprint`, `pos.sync.write`, `pos.sync.resolve`, `pos.audit.read`,
  `pos.store.unrestricted`. Owner: all 53. Store Manager: 49 (all except
  four identity-manage codes). Cashier: `pos.read`, `pos.sell`,
  `pos.day.open`, `pos.sync.write`, `orders.read`, `returns.read`,
  `returns.write`, `customer.read`, `inventory.read`, `catalog.read` —
  cashier can no longer void, close the day, or resolve sync conflicts.
- Access tokens (login + refresh) now also carry `name` and repeated
  `store_id` claims from `UserStore` assignments. POS fails closed for a
  cashier with no store assignment.
- Existing tenants: seed/map the 15 new codes manually (catalog code alone
  does not migrate a tenant DB) and have every user re-login. Migration
  detail + proof steps: POS_EXIT_CHECK §8.

## Slice 11 addendum — platform config (2026-12-20)

Run `sql/01_identity.sql` Slice 11 block once, re-seed permissions
(catalog 81 → 84: `platform.config.read/manage`,
`platform.approval.act`) and re-login. Then verify: apply RETAIL
template twice (second apply seeds nothing new, tenant edits kept);
toggle a flag and read effective config with/without store override;
create a numbering series, allocate an offline block, report-used and
check the gap; approval chain by amount band, requester cannot approve
own document, ordered + parallel decisions, delegation; workflow
transition check with required fields; calendar + generate 12 periods,
close one and confirm posting-allowed refuses; reference code
system-deactivate refused; data-scope grant/revoke. Partial by design:
step-level claim enforcement, consumer wiring, JWT flag embedding.

## Live-proof finding — empty roles/permissions at login (2026-12-20, fixed)

First live login on Babi's machine (Keycloak realm `anaya`, tenant
Anaya Living) returned `roles: {}` / `permissions: {}` although seeding
was correct (OWNER role + 97 permissions). Root cause:
`OAuthLoginCommand`/`RefreshTokenCommand` are anonymous, so the ambient
tenant is `Tenancy:DefaultTenantId`, and `GetWithRolesAsync` /
`GetPermissionCodesForRolesAsync` were tenant-filtered — they silently
matched nothing for every real tenant. `GetStoreIdsAsync` already had
the right shape (explicit tenant + `IgnoreQueryFilters`).

Fix: both repository methods now take `tenantId` explicitly, bypass the
query filter and match tenant on Users/UserRoles/Roles and
RolePermissions/Permissions. Login/refresh pass `user.TenantId`;
authenticated callers pass the claim/user tenant (RegisterUser,
UpdateUser, GetUser). Regression: `LoginRolesDbTests`
(RequiresPostgres) seeds under one tenant and reads under a foreign
ambient tenant. Workaround used live before the fix:
`Tenancy__DefaultTenantId=<tenant id>` — remove it after pulling the fix,
rebuild Identity, re-login and confirm `roles` contains `OWNER` and
`permissions` is non-empty; refresh must keep them.
