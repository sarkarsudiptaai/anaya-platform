# Anaya.Identity.Tests

Tests for the Identity microservice (port 5001) — the reference implementation
of the framework guidelines v2 in `SERVICE_BLUEPRINT.md`. Built bottom-up:
domain factories, then validators, then CQRS handlers against hand-written
in-memory fakes, then the HTTP layer end-to-end.

## What is tested

| File | What it covers | Needs a database? |
|---|---|---|
| `DomainTests.cs` | `Tenant` / `User` / `Role` / `Permission` / `UserIdentity` / `RefreshToken` factories — one failure case per invariant — plus `PermissionCatalog`: 38 codes, OWNER = all 38, STORE_MANAGER = 34 (all except the four `identity.*.manage` codes other than stores), CASHIER = 8, STOCK_KEEPER = 7 | No |
| `ValidatorTests.cs` | One valid + one invalid case per command validator: CreateTenant, RegisterUser (bad email format, empty Guid in RoleIds), OAuth login (valid code path, valid ID-token path, neither path, both paths, code without redirect URI), CreateRole (blank code), SetRolePermissions (empty list) | No |
| `HandlerTests.cs` | Handlers against hand-written in-memory fake repositories (no Moq): OAuth login via code with a known subject (tokens + roles + permissions, refresh row stored), OAuth login via ID token with email match (JIT links the identity), login unknown identity (same generic Unauthorized, "No account for this email — ask your administrator."), login when the provider rejects the code, login inactive user, refresh rotation (old revoked with `ReplacedByTokenId`, new pair issued), refresh reuse detection (presenting a rotated token revokes all tokens for the user), refresh expired / unknown token, CreateTenant seeds 4 roles + 38 permissions + OWNER assigned to the admin user (no credential of any kind), SetRolePermissions replaces the set, RegisterUser duplicate email → Conflict, RegisterUser success (user + role + outbox row) | No |
| `IdentityApiTests.cs` | Real API in memory via `WebApplicationFactory<Program>` with the OAuth provider stubbed by `StubExternalAuthProvider` (no real provider is called): `GET /health` → 200, `GET /health/ready` → 503 without a database, full flow (create tenant → OAuth login → create role → assign role → refresh → logout → refresh with revoked token → 401), login with unknown identity → 401, duplicate tenant code → 409 | Flow tests: yes; health tests: no |

Database tests are marked `[RequiresPostgres]` and are **skipped, not failed**,
when `IDENTITY_TEST_CONNECTION` is not set. The two health tests are plain
`[Fact]`s — they run with no database at all (the ready test points the app
at an unreachable database on purpose).

The full-flow API test creates its own tenant through the API, so that
tenant's rows carry the new tenant's id, not the fixture tenant id — the
test deletes those rows itself (`DeleteTenantDataAsync`); the fixture's
`Dispose` only covers rows stamped with the fixture tenant id.

## Run the unit tests (no database needed)

```bash
cd tests/Anaya.Identity.Tests
dotnet test
```

Database tests will show as skipped; the two health tests run.

## Run the database tests

```bash
# 1. Start PostgreSQL 13+ (gen_random_uuid() is built-in from 13).
# 2. Create the database and apply the Identity schema, then the auth delta:
createdb anaya_identity
psql -d anaya_identity -f ../../anaya-backend-framework/sql/01_identity.sql
psql -d anaya_identity -f ../../anaya-backend-framework/sql/01b_identity_auth.sql

# 3. Point the tests at it (dev-only password — never a real one):
export IDENTITY_TEST_CONNECTION="Host=localhost;Database=anaya_identity;Username=anaya;Password=anaya_dev_only"

# 4. Run:
dotnet test
```

## VM limit — `dotnet test` cannot run in this workspace VM

`dotnet test` fails here even for the unit tests: vstest's testhost connects
back over localhost TCP, and this VM redirects .NET localhost TCP to the
egress proxy, so the testhost never connects. This is an environment limit,
not a code problem — Babi's machine is unaffected. In this VM the test
project is verified by `dotnet build` only; run `dotnet test` on a dev
machine.

## Public surface — verified against the src build (2026-11-21)

The Identity Domain / Application / Infrastructure / Api projects were built
in parallel with these tests from the same blueprint, and this test project
was aligned to them by reading the finished src files — not from the
blueprint alone. Where the src build differs from the blueprint, the tests
follow the src build and the difference is recorded under "Blueprint gaps"
below.

- **Namespaces are folder-based**, unlike Catalog's flat namespaces:
  commands live in `Anaya.Identity.Application.Commands.{Auth,Tenants,
  Users,Roles,...}`, repositories in `...Application.Repositories`,
  services in `...Application.Services`, DTOs in `...Application.Dtos`,
  `IIdentityDbContext` in flat `Anaya.Identity.Application`.
- **Factories take the tenant id first and assign their own Guid id**:
  `Tenant.Create(code, name, subdomain)`;
  `User.Create(tenantId, email, fullName, phone, status = Active)`
  (rejects blank and `@`-less email); `Role.Create(tenantId, code, name,
  description)`; `Permission.Create(tenantId, code, name, module)`;
  `RefreshToken.Create(tenantId, userId, tokenHash, expiresAt)`;
  `UserIdentity.Create(tenantId, userId, provider, subject)` — links a
  local user to one external OAuth identity; provider and subject are
  required, the subject is the stable key (emails can change at the
  provider). No password of any kind is stored here — or anywhere on
  this platform; authentication is delegated to the provider.
  `UserRole.Create(tenantId, userId, roleId)`;
  `RolePermission.Create(tenantId, roleId, permissionId)`;
  `Organisation.Create(tenantId, legalName, gstin, pan)`.
  New tenants start as **TRIAL**, not ACTIVE. `User.Deactivate()` is void
  (mirroring `Sku.Deactivate()`); `RefreshToken.Revoke(DateTimeOffset,
  Guid? replacedBy = null)` returns `Result`; `IsRevoked` is a property,
  `IsExpired(now)` a method.
- **PermissionCatalog** (static, Domain): `All : IReadOnlyList<string>`,
  `StandardRoles : IReadOnlyList<StandardRoleDefinition(Code, Name,
  Permissions)>`, plus the named mappings `OwnerPermissions`,
  `StoreManagerPermissions`, `CashierPermissions`,
  `StockKeeperPermissions` and the helpers `DisplayNameFor(code)` /
  `ModuleFor(code)`. Role codes: `OWNER`, `STORE_MANAGER`, `CASHIER`,
  `STOCK_KEEPER`.
- **OAuth, no passwords anywhere.** Authentication is delegated to an
  external OAuth 2.0 / OIDC provider via `IExternalAuthProvider`
  (Application/Services): `ExchangeCodeAsync(code, redirectUri, ct)` and
  `ValidateIdTokenAsync(idToken, ct)`, both returning
  `Result&lt;ExternalIdentity&gt;` where `ExternalIdentity` is the record
  `{ Provider, Subject, Email, FullName }`. The platform stores no
  password, hash, or secret for any user — the provider proves who the
  user is; this service only decides what they may do and mints the
  platform JWT. The first login creates the `UserIdentity` link by email
  match (JIT linking, no auto-provisioning). The real implementation is
  the generic OIDC provider (`OidcAuthProvider`, Infrastructure/Auth)
  configured via `OAuth:*`; swapping providers = a new
  `IExternalAuthProvider` implementation + config. In tests the provider
  is a hand-written fake: `FakeExternalAuthProvider` (handler tests) and
  `StubExternalAuthProvider` (API tests, swapped in via
  `ConfigureTestServices`).
- **Commands** (records): `OAuthLoginCommand(AuthorizationCode,
  RedirectUri, IdToken)` — exactly one path (code + redirect URI, or ID
  token); `RefreshTokenCommand(RefreshToken)`, `LogoutCommand(RefreshToken)`,
  `CreateTenantCommand(Code, Name, Subdomain, LegalName, Gstin, Pan,
  AdminEmail, AdminFullName)`,
  `RegisterUserCommand(Email, FullName, Phone, RoleIds)`,
  `CreateRoleCommand(Code, Name, Description)`,
  `SetRolePermissionsCommand(RoleId, PermissionIds)`.
- **Handlers** and their constructor dependencies are listed in full in the
  `HandlerTests.cs` header comment. Roles for the access token come from
  `IUserRepository.GetWithRolesAsync` (returns a `UserWithRoles` record —
  the domain entities carry NO navigation properties); permission codes
  from `IRoleRepository.GetPermissionCodesForRolesAsync`.
  `IUserIdentityRepository` adds `GetByProviderSubjectAsync(provider,
  subject, ct)` (unfiltered at login, like `GetByEmailAsync`).
  `IJwtTokenService` adds `int AccessTokenLifetimeSeconds` (900) and
  `TimeSpan RefreshTokenLifetime` (7 days).
- **DTOs**: `AuthResponse(AccessToken, RefreshToken, ExpiresInSeconds,
  UserId, TenantId, Roles, Permissions)`; `TenantDto` / `UserDto` /
  `RoleDto` records with `From(entity)` mappers.
- **API**: routes and status codes as listed in the `IdentityApiTests.cs`
  header comment (camelCase JSON; `ApiControllerBase` maps a successful
  non-generic `Result` to **204 NoContent**, so assign-role and logout are
  204; assign-role takes the role id in the route,
  `POST /api/users/{id}/roles/{roleId}`, with no body).

## Blueprint gaps this test project surfaced

1. **Permission count is 38, not 36 (blueprint §8).** The blueprint's own
   module list has 16 modules — 16 × 2 = 32 + 6 `identity.*.manage` = 38
   — and the Domain build seeds exactly that list. The blueprint's "36
   codes / (30 codes) / 15 modules" is stale arithmetic. These tests
   assert 38. If the platform decision is 36 after all, two module codes
   must be named and dropped from the catalog (and from
   `StoreManagerPermissions`, which is 38 − 4 = 34). Until that decision,
   the blueprint text needs a correction, not the code.
2. **SetRolePermissions validator has no list-non-empty rule.** It only
   has `RuleForEach(PermissionIds).NotEmpty()` — an empty list passes
   validation and the handler then clears the role's permissions. The
   invalid validator case in `ValidatorTests` is a list containing an
   empty Guid, which is what the validator actually rejects. If an empty
   list should be a 400, add `RuleFor(x => x.PermissionIds).NotEmpty()`
   to the validator.
3. **CreateTenant TenantId — resolved in the handler's favour.** The
   handler sets TenantId explicitly on every row through the factories
   (which take the tenant id first), so the signup flow does not depend
   on DbContext stamping from the ambient provider. The
   `CreateTenant` handler test asserts the seeded rows carry the new
   tenant's id, and that holds.
4. **`Errors.Unauthorized` / `Errors.Forbidden`** (blueprint §9) now exist
   in Shared Kernel — the parallel build added them. The handler tests
   assert the error *code string* (`"unauthorized"`) and the exact
   messages as implemented in the handlers: `"Invalid identity."`
   (unknown identity / inactive user / provider rejection),
   `"No account for this email — ask your administrator."` (no local
   user at all), `"Invalid refresh token."`.

## What is NOT covered here

- **RabbitMQ relay publishing.** `OutboxRelayWorker` reads `outbox_events`
  and publishes to RabbitMQ. There is no Docker/RabbitMQ in CI here, so
  that path is checked by hand instead: run the API, create a tenant, then
  watch the outbox row flip from `PENDING` to `PUBLISHED`:
  ```sql
  SELECT event_type, status, published_at
  FROM identity.outbox_events
  ORDER BY occurred_at DESC LIMIT 5;
  ```
- **The ValidationBehavior pipeline.** Validators are tested directly;
  the pipeline that runs them before every handler (blueprint §4) is
  exercised implicitly by the API tests (a 400 on invalid input), not
  unit-tested in isolation.
- **Other services' tests.** Each service gets its own test project from
  the same template; only Identity is covered here.
- **Load, failure-injection and reconciliation tests.** Those belong to the
  per-module test packs in the planning file (Step 5), not to this template.
