# Anaya Platform — Service Blueprint (framework guidelines v2)

The standard every microservice is built to, from day one. Identity (5001) is the
reference implementation. Catalog will be aligned to this blueprint as template v2
after Identity is green — until then Catalog keeps its v1 shape (services, no CQRS,
minimal-API endpoints) and Babi's exit check on it still stands.

Date: 2026-11-21. Supersedes the Catalog-v1 shape only; the SQL conventions in
`anaya-backend-framework/CONVENTIONS.md` and Gate G1 still stand.

## 1. Projects per service (Identity example)

```
src/Services/Identity/
  Anaya.Identity.Domain/         net8.0, refs Shared.Kernel only. No NuGet packages.
  Anaya.Identity.Application/    refs Domain, Shared.Kernel, Shared.Contracts.
                                 Packages: MediatR 12.x, FluentValidation 11.x,
                                 Microsoft.EntityFrameworkCore 8.0.10,
                                 Microsoft.Extensions.Caching.Abstractions 8.0.0.
  Anaya.Identity.Infrastructure/ refs Application, Domain, Shared.Kernel.
                                 Packages: Microsoft.EntityFrameworkCore 8.0.10,
                                 Npgsql.EntityFrameworkCore.PostgreSQL 8.0.10,
                                 Microsoft.Extensions.Hosting 8.0.1,
                                 Microsoft.Extensions.Caching.StackExchangeRedis 8.0.10,
                                 RabbitMQ.Client 6.8.1,
                                 Microsoft.AspNetCore.Authentication.JwtBearer 8.0.10
                                   (token creation types come with it),
                                 No extra package for OAuth: the generic OIDC provider uses
                                 plain HttpClient + System.IdentityModel.Tokens.Jwt (comes with JwtBearer).
  Anaya.Identity.Api/            refs Application, Infrastructure, Shared.Kernel,
                                 Shared.Security. Microsoft.NET.Sdk.Web.
                                 Packages: Swashbuckle.AspNetCore 6.8.1,
                                 Microsoft.Extensions.Diagnostics.HealthChecks.EntityFrameworkCore 8.0.10,
                                 Microsoft.AspNetCore.Authentication.JwtBearer 8.0.10.
  Anaya.Identity.Tests/          refs Api, Application, Domain, Shared.Kernel, Shared.Contracts.
                                 Packages: Microsoft.NET.Test.Sdk 17.11.1, xunit 2.9.2,
                                 xunit.runner.visualstudio 2.8.2, FluentAssertions 6.12.0,
                                 Microsoft.AspNetCore.Mvc.Testing 8.0.10,
                                 Microsoft.EntityFrameworkCore 8.0.10,
                                 Npgsql.EntityFrameworkCore.PostgreSQL 8.0.10.
src/Shared/Anaya.Shared.Security/  net8.0, refs Shared.Kernel.
                                 Package: Microsoft.AspNetCore.Authorization 8.0.0.
                                 Used by EVERY service's Api for permission checks.
```

Mirror Catalog's csproj versions exactly for shared packages. All projects:
`<TargetFramework>net8.0</TargetFramework>`, `<Nullable>enable</Nullable>`,
`<ImplicitUsings>enable</ImplicitUsings>`. No EF migrations anywhere — the schema is
managed by Babi's SQL files; a DbContext NEVER calls EnsureCreated or Migrate.
`Anaya.sln` gains the new projects with fresh GUIDs, under solution folders
`src/Services/Identity` and `src/Shared`; keep the file's Windows-style backslash
paths. `docker/docker-compose.yml` gains an `identity` service on port 5001
(mirror the existing catalog entry: postgres:16-alpine, rabbitmq, redis).

## 2. Layer rules

- **Domain**: entities + value rules only. No EF Core, no MediatR, no JSON, no HTTP.
  Entities: private setters, private parameterless ctor for EF, `public static Result<T>
  Create(...)` factory that enforces invariants and returns `Result<T>.Failure(
  Errors.Validation(...))` on bad input. State changes go through methods
  (`Update(...)`, `Deactivate()`) that return `Result`. Copy the Sku.cs shape.
- **Application**: CQRS handlers, validators, DTOs, repository interfaces, the
  `IIdentityDbContext` slice. NEVER references Infrastructure (the concrete
  DbContext implements the interface; the Api wires them together).
- **Infrastructure**: EF Core DbContext + mappings, repository implementations,
  outbox writer/relay, token service, OAuth provider, cache.
- **Api**: controllers only. Thin: parse input, send the command/query through
  MediatR `ISender`, map the `Result` to HTTP. No business logic, no direct
  DbContext use.

## 3. Repository pattern (Entity Framework)

- `IRepository<T> where T : class` in `Application/Repositories/`:
  `GetByIdAsync(Guid id, ct)`, `ExistsAsync(Expression<Func<T,bool>> predicate, ct)`,
  `ListAsync(Expression<Func<T,bool>>? predicate, PaginationParams paging, ct)`
  returning `PagedResult<T>` (deterministic order: CreatedAt, then Id),
  `Add(T entity)`, `Remove(T entity)`. No `IQueryable<T>` leaks out.
- Aggregate-specific interfaces extend it where the aggregate needs more, e.g.
  `IUserRepository : IRepository<User>` adds `GetByEmailAsync(string email, ct)`
  and `GetWithRolesAsync(Guid userId, ct)`; `IRoleRepository` adds
  `GetByCodeAsync(string code, ct)`; `IRefreshTokenRepository` adds
  `GetByTokenHashAsync(string tokenHash, ct)` and `RevokeAllForUserAsync(Guid userId, ct)`;
  `IUserIdentityRepository` adds `GetByProviderSubjectAsync(string provider, string subject, ct)`.
- Implementations in `Infrastructure/Repositories/`: generic `EfRepository<T>` over
  `IIdentityDbContext`, specific ones extend it. Repositories NEVER call
  SaveChanges — the handler saves once, so the entity change and the outbox row
  commit or roll back together.
- Unit of work is the DbContext: `IUnitOfWork` in Application is one method,
  `Task<int> SaveChangesAsync(CancellationToken)`, implemented by the DbContext
  itself (register `AddScoped<IUnitOfWork>(sp => sp.GetRequiredService<IdentityDbContext>())`,
  same trick Catalog uses for `ICatalogDbContext`).
- `IIdentityDbContext` (Application, mirrors `ICatalogDbContext`): a `DbSet<T>` per
  table — Tenants, Organisations, Regions, Stores, Registers, Users, Roles,
  Permissions, RolePermissions, UserRoles, UserStores, ApprovalLimits,
  UserIdentities, RefreshTokens, OutboxEvents, InboxEvents — plus SaveChangesAsync.
- Unique-violation detection: reuse Catalog's approach — `PostgresExceptionHelper`
  (reflection on `PostgresException.SqlState == "23505"`, no Npgsql reference in
  Application); a 23505 becomes `Result.Failure(Errors.Conflict(...))`.

## 4. CQRS from day one (MediatR)

- Markers in `Application/Cqrs/Mediator.cs`:
  `ICommand<TResponse> : IRequest<Result<TResponse>>`,
  `ICommand : IRequest<Result>`,
  `IQuery<TResponse> : IRequest<Result<TResponse>>`.
- Handlers implement `IRequestHandler<TCommand, Result<T>>` / `IRequestHandler<TQuery,
  Result<T>>`. One handler per command/query, in `Application/Commands/` and
  `Application/Queries/` grouped by aggregate (Tenants/, Users/, Roles/, Auth/, ...).
- Handlers depend on repositories + `IUnitOfWork` + `IOutboxWriter` (+ `IExternalAuthProvider`
  / `IJwtTokenService` for auth). They never touch a DbContext or DbSet directly.
- Validation pipeline: `ValidationBehavior<TRequest, TResponse> :
  IPipelineBehavior<TRequest, TResponse>` runs every `IValidator<TRequest>` before
  the handler. On failure it returns WITHOUT calling next: `Result.Failure(
  Errors.Validation(...))` when TResponse is `Result`, `Result<T>.Failure(...)`
  when it is `Result<T>` (build via the generic type), and throws
  `ValidationException` otherwise (cannot happen — every command/query returns a
  Result). Register as open generic `IPipelineBehavior<,>`.
- Registration in `Application/DependencyInjection.cs` (`AddIdentityApplication()`):
  `services.AddMediatR(cfg => cfg.RegisterServicesFromAssembly(...Application...))`,
  `services.AddValidatorsFromAssembly(...)`, the pipeline behaviour, and every
  repository interface is registered in Infrastructure, NOT here.
- DTOs: records in `Application/Dtos/` with `public static XDto From(Entity e)`
  mappers, same as Catalog's DTOs.

## 5. Validation before logic (FluentValidation)

- One validator per command/query (`AbstractValidator<T>`), in the same folder as
  the command. Rules mirror domain invariants and DDL constraints: required
  strings non-empty, email format, code patterns, GUIDs non-empty, enums limited
  to the DDL CHECK values. Uniqueness (code/email already taken) is checked in the handler
  against the repository, NOT in the validator — validators never touch the DB.
- The pipeline behaviour (section 4) is what guarantees validation runs before any
  handler logic, for every command/query, with no per-handler code.

## 6. Domain entities (Identity)

Map `sql/01_identity.sql` plus `sql/01b_identity_auth.sql` exactly. DDL CHECK values
are the only allowed values — encode them as `const string` fields on the entity.

| Entity | Table | Notes |
|---|---|---|
| Tenant | tenants | NO tenant_id column — the row IS the tenant. Implements `IHasCreatedAt` only, plus plain UpdatedAt/CreatedBy/UpdatedBy/Version properties. DbContext configures it with its own `ConfigureTenant` (no tenant query filter) and SaveChangesAsync stamps it explicitly. |
| Organisation | organisations | IAuditable. `legal_name`/`gstin`/`pan` nullable. |
| Region | regions | IAuditable. UNIQUE (tenant_id, code). FK organisation. |
| Store | stores | IAuditable. `store_type` HQ/STORE/WAREHOUSE, `status` ACTIVE/INACTIVE. UNIQUE (tenant_id, code). |
| Register | registers | IAuditable. `opening_cash` numeric(18,2). UNIQUE (tenant_id, store_id, code). |
| User | users | IAuditable. `email` UNIQUE globally, `status` ACTIVE/INACTIVE/INVITED. |
| Role | roles | IAuditable. UNIQUE (tenant_id, code). |
| Permission | permissions | IAuditable. UNIQUE (tenant_id, code) after the 01b delta. `module` nullable. |
| RolePermission | role_permissions | IHasTenant + IHasCreatedAt only. Composite PK (role_id, permission_id). |
| UserRole | user_roles | IHasTenant + IHasCreatedAt only. UNIQUE (user_id, role_id). |
| UserStore | user_stores | IHasTenant + IHasCreatedAt only. UNIQUE (user_id, store_id). |
| ApprovalLimit | approval_limits | IAuditable. UNIQUE (tenant_id, role_id, document_type). `max_amount` nullable numeric(18,2). |
| UserIdentity | user_identities | IHasTenant + IHasCreatedAt only. `provider` + `subject` link a user to one external OAuth identity. UNIQUE (provider, subject) and UNIQUE (user_id, provider). |
| RefreshToken | refresh_tokens | IHasTenant + IHasCreatedAt only. `token_hash` UNIQUE, `expires_at`, `revoked_at` nullable, `replaced_by_token_id` nullable self-FK. |

`Interfaces.cs` in Identity Domain copies Catalog's `IHasTenant`, `IHasCreatedAt`,
`IAuditable` verbatim (same semantics, same names). DbContext mapping copies the
`CatalogDbContext` shape: `ConfigureAuditable<T>` helper (string-based Id key,
tenant query filter, snake_case columns, schema `"identity"` in `ToTable`), explicit
per-entity configure methods, check constraints via `ToTable(..., tb =>
tb.HasCheckConstraint(...))`, indexes mirroring the DDL UNIQUEs. SaveChangesAsync
copies Catalog's stamping (TenantId from provider, CreatedAt/UpdatedAt/Version)
plus the explicit Tenant branch above.

## 7. OAuth auth (this service mints the platform tokens; no service calls Identity per request)

- **No passwords, anywhere.** Nothing in this platform stores, hashes, or checks
  a password. Authentication is delegated to an external OAuth 2.0 / OpenID
  Connect provider. The provider proves who the user is; this service only
  decides what that user may do (roles/permissions) and mints the platform JWT
  that carries those permissions to the other services.
- **Interface-based, provider-swappable**: `IExternalAuthProvider`
  (Application/Services/) — `Task<Result<ExternalIdentity>>
  ExchangeCodeAsync(string code, string redirectUri, ct)` and
  `Task<Result<ExternalIdentity>> ValidateIdTokenAsync(string idToken, ct)`;
  `ExternalIdentity` record `{ Provider, Subject, Email, FullName }`. The v1
  implementation is generic OIDC (Infrastructure/Auth/OidcAuthProvider): reads
  the provider's discovery document (`OAuth:Authority` +
  `/.well-known/openid-configuration`), exchanges the code at the token
  endpoint, validates the ID-token signature against the provider JWKS
  (issuer/audience/expiry). No extra NuGet package — plain HttpClient +
  System.IdentityModel.Tokens.Jwt. Config `OAuth:Provider` (a name, e.g.
  "google"), `OAuth:Authority`, `OAuth:ClientId`, `OAuth:ClientSecret` (never
  committed; environment/config only). Swapping providers = a new implementation
  of the same interface + config; nothing else changes.
- **Tokens**: `IJwtTokenService` (Application) — `string CreateAccessToken(User user,
  IReadOnlyList<string> roles, IReadOnlyList<string> permissions)`,
  `string CreateRefreshToken()` (64 random bytes, Base64Url), `string
  HashRefreshToken(string token)` (SHA-256 hex — only the hash is stored).
  Infrastructure implements it with `System.IdentityModel.Tokens.Jwt`. Config
  `Jwt:SigningKey` (HMAC-SHA256, minimum 32 chars — fail fast at startup if
  missing/short), `Jwt:Issuer`, `Jwt:Audience`, `Jwt:AccessTokenMinutes` = 15,
  `Jwt:RefreshTokenDays` = 7. Access-token claims: `sub` = user id,
  `tenant_id`, `email`, `role` (repeated), `perm` (repeated permission codes).
  Dev signing key in `appsettings.Development.json` is a placeholder marked
  DEV ONLY — a real deployment takes it from environment/config, never committed.
- **Login** (`POST /api/auth/login`, anonymous): `OAuthLoginCommand { string?
  AuthorizationCode, string? RedirectUri, string? IdToken }` — validator:
  exactly one path (code + redirectUri, or idToken). Handler: resolve the
  external identity through `IExternalAuthProvider` → find `user_identities` by
  (provider, subject), unfiltered → if none, find the user by email, unfiltered;
  if a user exists, create the identity link (JIT linking); if no user exists,
  return Unauthorized "No account for this email — ask your administrator."
  (no auto-provisioning in v1) → user must be ACTIVE → load roles +
  permissions → mint access + refresh tokens → store the refresh-token hash →
  return `AuthResponse { AccessToken, RefreshToken,
  ExpiresInSeconds, UserId, TenantId, Roles, Permissions }`. Unknown identity and
  inactive user return the same generic Unauthorized
  (`Errors.Unauthorized` — see section 9).
- **Refresh** (`POST /api/auth/refresh`, anonymous): hash the presented token,
  look it up unfiltered; must exist, not revoked, not expired; user must be
  ACTIVE. Rotate: mark old token revoked with `ReplacedByTokenId` = new token's
  id, issue a new pair. **Reuse detection**: presenting an already-revoked token
  that was rotated (`ReplacedByTokenId` set) means possible theft — revoke ALL
  refresh tokens for that user and return Unauthorized.
- **Logout** (`POST /api/auth/logout`, authenticated): revoke the presented refresh
  token (hash lookup, set RevokedAt). No outbox event for login/refresh/logout —
  token issuance is internal, not a domain event for other services.
- **RegisterUser** (`POST /api/users`, permission `identity.users.manage`):
  creates User (ACTIVE) + optional RoleIds in one SaveChanges; no credential of
  any kind is stored; outbox `IdentityUserCreated`. Email must be unique (23505 →
  Conflict). The user signs in with OAuth afterwards; the provider subject links
  to the user on first login by email match.
- **CreateTenant** (`POST /api/tenants`, anonymous — this is signup): one
  transaction creates Tenant + Organisation (legal name/gstin/pan optional) +
  seeds the standard roles and permissions for that tenant (section 8) +
  creates the first admin user (email only, no credential) + assigns the OWNER role.
  Outbox `IdentityTenantCreated`. Command fields: Code, Name, Subdomain?,
  LegalName?, Gstin?, Pan?, AdminEmail, AdminFullName. The admin's OAuth subject
  links to the admin user on first login, by email match.
- **Tenancy at runtime**: `HttpContextTenantProvider` (Api) implements
  `ITenantProvider`: `tenant_id` claim from the JWT when authenticated, else the
  configured `Tenancy:DefaultTenantId` (dev default
  `00000000-0000-0000-0000-000000000001`). Registered scoped. Login/refresh
  handlers bypass the tenant filter as noted above; every other query is
  tenant-filtered by the DbContext. The `tenants` table itself has no tenant
  filter — reads of other tenants are gated by authorization (section 8), not
  by a query filter; a platform-admin concept is a later step, recorded here,
  not silently assumed.
- **Tenancy in background workers (consumers, relay):** a worker scope has no
  HTTP request, so the claim/default path would silently stamp the *default*
  tenant on everything the worker writes — including outbox rows, whose
  `tenant_id` column downstream services may filter on. The provider
  therefore carries a settable `OverrideTenantId` behind the kernel interface
  `IOverrideableTenantProvider` (Inventory's HttpContextTenantProvider is the
  reference, added 2026-12-04): a consumer worker sets it from the event's
  tenant immediately after `CreateScope()` and before resolving its handler,
  and the Api registers all three — the concrete provider, `ITenantProvider`
  and `IOverrideableTenantProvider` — from the same scoped instance, so the
  override reaches the OutboxWriter and the DbContext in that scope. The
  override lives only in that scope and can never leak across messages.
  Consumer handlers still take the tenant from the event explicitly for the
  rows they create — the override is what makes the *ambient* provider agree
  with it. (Do not let Infrastructure reference the Api project to reach the
  concrete provider — the layering arrow is Api → Infrastructure, never the
  reverse; that is why the override is a kernel interface.)

## 8. Loosely coupled authorization (permissions, not roles, at the edge)

- Permission codes are strings like `identity.users.manage`, `catalog.skus.write`.
  They are the ONLY thing a service checks. Roles are just named bundles of
  permissions, managed here. A service never hard-codes a role name and never
  calls Identity to ask "may this user do X" — it validates the JWT locally
  (shared signing key via config) and checks the `perm` claims in the token.
- `Anaya.Shared.Security` (new shared project, used by every service's Api):
  `PermissionRequirement : IAuthorizationRequirement { string Code }`;
  `PermissionAuthorizationHandler : AuthorizationHandler<PermissionRequirement>`
  (succeeds iff the user has a `perm` claim equal to Code);
  `PermissionPolicyProvider : IAuthorizationPolicyProvider` (falls back to
  `DefaultAuthorizationPolicyProvider`; for a policy name starting with `perm:`
  it builds a policy with `new PermissionRequirement(code)` on demand);
  `RequirePermissionAttribute : AuthorizeAttribute` (ctor sets
  `Policy = $"perm:{code}"`); `AddPermissionAuthorization(this IServiceCollection)`
  registering the provider + handler as singletons.
- Each Api registers JWT bearer auth (section 7 token validation parameters:
  ValidateIssuerSigningKey, ValidateIssuer/Audience/Lifetime, ClockSkew 30s)
  + `AddPermissionAuthorization()` + a **fallback policy requiring an
  authenticated user for every controller**, with `[AllowAnonymous]` only on
  `/health`, `/health/ready`, AuthController, and `TenantsController.Create`.
  (Production note, not v1: move from shared symmetric key to RS256 + JWKS so
  services verify with a public key and Identity alone holds the private key.)
- **Seed catalog** (`PermissionCatalog`, static, in Domain): 38 codes.
  Identity: `identity.tenants.manage`, `identity.users.manage`,
  `identity.roles.manage`, `identity.permissions.manage`, `identity.stores.manage`,
  `identity.approval-limits.manage`. One `.read` + `.write` pair per other
  module: catalog, pricing, procurement, production, inventory, warehouse, pos,
  orders, returns, customer, finance, gst, planning, exceptions, reporting,
  integration (30 codes). `CreateTenant` inserts one permission row per code for
  the new tenant and the four standard roles with this v1 mapping (changeable
  later via SetRolePermissions): OWNER = all 38; STORE_MANAGER = all except the
  four tenants/users/roles/permissions manage codes (34 total — keeps
  `identity.stores.manage` and `identity.approval-limits.manage`); CASHIER = pos.read, pos.write,
  orders.read, returns.read, returns.write, customer.read, inventory.read,
  catalog.read; STOCK_KEEPER = inventory.read, inventory.write, warehouse.read,
  warehouse.write, catalog.read, procurement.read, production.read.
- Outbox events (append to `Shared.Contracts/Events.cs`, do not touch existing):
  `IdentityTenantCreated(Guid TenantId, string Code, string Name, DateTimeOffset OccurredAt)`,
  `IdentityUserCreated(Guid TenantId, Guid UserId, string Email, DateTimeOffset OccurredAt)`,
  `IdentityUserDeactivated(Guid TenantId, Guid UserId, DateTimeOffset OccurredAt)`,
  `IdentityRoleCreated(Guid TenantId, Guid RoleId, string Code, DateTimeOffset OccurredAt)`,
  `IdentityRolePermissionsChanged(Guid TenantId, Guid RoleId, DateTimeOffset OccurredAt)`,
  `IdentityUserRolesChanged(Guid TenantId, Guid UserId, DateTimeOffset OccurredAt)`.
  Payloads are camelCase JSON, written by `IOutboxWriter` in the same SaveChanges
  as the change (copy Catalog's OutboxWriter; relay worker copies Catalog's
  OutboxRelayWorker with `IdentityDbContext`, exchange `anaya.events`, 5s / 50).

## 9. Controllers (interaction layer)

- `ControllerBase`, `[ApiController]`, `[Route("api/[controller]")]`, one controller
  per aggregate: Auth, Tenants, Users, Roles, Permissions, Organisations, Regions,
  Stores, Registers, ApprovalLimits. Inject MediatR `ISender` only.
- `ApiControllerBase` (Api project) with `protected ActionResult
  ToActionResult<T>(Result<T> result)` / `ToActionResult(Result result)` mapping
  `Errors` codes: `not_found` → 404, `conflict` → 409, `validation` → 400,
  `unauthorized` → 401, `forbidden` → 403, anything else → 500 ProblemDetails.
  Add `Errors.Unauthorized(string)` and `Errors.Forbidden(string)` to Shared Kernel
  (additive only — do not change existing methods).
- Endpoints (v1): Auth — login/refresh/logout. Tenants — create (anonymous),
  get by id, list (paged). Users — create, get, list (paged, optional search),
  deactivate, assign/remove roles, set stores. Roles — create, get, list,
  set permissions, get permissions. Permissions — list for tenant. Organisations,
  Regions, Stores, Registers, ApprovalLimits — create, get, list (paged);
  update where the entity has updatable fields. **No DELETE endpoints in v1**
  except removing a role from a user, a permission from a role, and a store from
  a user — deactivation replaces deletion for users/roles. Creates return 201
  with `CreatedAtAction`; lists return `PagedResult<TDto>`. An idempotent
  replay of a create returns 200 with the original document: the handler
  returns `Result<T>.SuccessReplay` and the controller returns `Ok` when
  `result.IsReplay` is true (fixed 2026-12-04 — before that, every create
  controller returned 201 unconditionally, so the POS/Orders Api tests that
  asserted 200 on replay would have failed if executed).
- `Program.cs` mirrors Catalog's (DbContext + `IIdentityDbContext` scoped from the
  concrete context + `IUnitOfWork`, `HttpContextTenantProvider` scoped,
  `IOutboxWriter`, `AddIdentityApplication()` / `AddIdentityInfrastructure()`,
  Redis-or-memory cache, Swagger in Development only, global exception handler →
  500 ProblemDetails, `/health` 200, `/health/ready` DbContext check, auth
  middleware order `UseAuthentication()` then `UseAuthorization()`, `MapControllers()`,
  `public partial class Program {}` for tests). Port 5001
  (`Properties/launchSettings.json`, Dockerfile `EXPOSE 5001`, compose).
  `appsettings.json`: `ConnectionStrings:Identity`
  (`Host=localhost;Port=5432;Database=anaya_identity;Username=postgres;Password=<from-env>),
  `Jwt:{...}`, `OAuth:{Provider,Authority,ClientId,ClientSecret}`, `Tenancy:DefaultTenantId`, `Redis:ConnectionString`, `RabbitMQ:{Host,Username,Password}`.

## 10. Tests (mirror Catalog's test project)

- `RequiresPostgresAttribute` + `TestFixture` copied from Catalog tests, env var
  `IDENTITY_TEST_CONNECTION`; DB tests (register → OAuth login with the provider
  stubbed by a test double → refresh → logout
  through `WebApplicationFactory<Program>`, tenant creation end-to-end,
  role/permission assignment, reuse-detection revocation) are skipped without it.
- Unit tests (no DB): domain factories (one failure case per invariant), validators
  (valid + one invalid case each), handlers against hand-written in-memory fake
  repositories (login success/unknown identity via a fake `IExternalAuthProvider`, refresh rotation, CreateTenant
  seeds 4 roles + 38 permissions, SetRolePermissions). No Moq — hand fakes.
- `tests/README.md` documents how to run (incl. the VM limit: `dotnet test`
  cannot run in this VM — vstest's testhost localhost TCP is redirected to the
  egress proxy; Babi's machine is unaffected).

## 11. Service order after Identity

Identity (5001) → Catalog alignment to this blueprint (template v2; the Catalog
exit check is re-run against v2) → Pricing (5003) → Procurement (5004) →
Production (5005) → Inventory (5006) → Warehouse (5007) → POS (5008) →
Orders (5009) → Returns (5010) → Customer (5011) → Finance (5012) → GST (5013)
→ Planning (5014) → Exceptions (5015) → Reporting (5016, Mongo) → Integration
(5017). Gateway (5000) alongside Identity/Pricing — it routes to services and
validates tokens the same way. One service per step, exit check per service,
no service starts until the previous one's check is green.

## 12. What this blueprint deliberately does NOT decide

- RS256/JWKS for production token verification (symmetric key in v1, section 8).
- Platform-admin concept for cross-tenant reads (section 7).
- SSO / external identity providers — DECIDED 2026-11-21 (Babi): OAuth 2.0 /
  OIDC via `IExternalAuthProvider` (section 7), generic OIDC implementation in
  v1, no passwords stored anywhere. Still open: which provider (Google,
  Microsoft Entra, Keycloak, Auth0, other) — set in `OAuth:*` config.
- The M01 signature items (UoM per SKU, variants, subcontracting) — unchanged,
  still open.
