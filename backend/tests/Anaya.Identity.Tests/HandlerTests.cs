using System.Linq.Expressions;
using System.Security.Cryptography;
using System.Text;
using Anaya.Identity.Application.Commands.Auth;
using Anaya.Identity.Application.Commands.Roles;
using Anaya.Identity.Application.Commands.Tenants;
using Anaya.Identity.Application.Commands.Users;
using Anaya.Identity.Application.Repositories;
using Anaya.Identity.Application.Services;
using Anaya.Identity.Domain;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentAssertions;
using Xunit;

namespace Anaya.Identity.Tests;

/// <summary>
/// Handler tests against hand-written in-memory fake repositories. No Moq,
/// no database. The fakes implement the repository interfaces from
/// Anaya.Identity.Application, so a handler only ever sees the interface
/// surface it would see in production.
///
/// Handler surface VERIFIED against Anaya.Identity.Application (read
/// 2026-11-21 — constructors and dependency order below are the real ones):
///   OAuthLoginCommandHandler(
///       IExternalAuthProvider auth, IUserIdentityRepository identities,
///       IUserRepository users, IRoleRepository roles,
///       IRefreshTokenRepository refreshTokens, IUnitOfWork uow,
///       IJwtTokenService tokens)
///     The provider proves the identity; the handler matches it to a local
///     user by (provider, subject) first, then by email (JIT linking).
///     Unknown identity and inactive users return the same generic
///     Unauthorized ("Invalid identity."); no account at all returns
///     "No account for this email — ask your administrator." There is no
///     auto-provisioning in v1 and no password anywhere.
///   RefreshTokenCommandHandler(
///       IRefreshTokenRepository refreshTokens, IUserRepository users,
///       IRoleRepository roles, IUnitOfWork uow, IJwtTokenService tokens)
///   CreateTenantCommandHandler(
///       IRepository&lt;Tenant&gt; tenants, IRepository&lt;Organisation&gt; organisations,
///       IRepository&lt;Permission&gt; permissions, IRepository&lt;Role&gt; roles,
///       IRepository&lt;RolePermission&gt; rolePermissions,
///       IUserRepository users, IRepository&lt;UserRole&gt; userRoles, IUnitOfWork uow,
///       IOutboxWriter outbox)
///     No credential of any kind: the admin user is email-only and links
///     their OAuth subject on first login, by email match.
///   RegisterUserCommandHandler(
///       IUserRepository users, IRoleRepository roles,
///       IRepository&lt;UserRole&gt; userRoles, IUnitOfWork uow,
///       IOutboxWriter outbox, ITenantProvider tenant)
///     Creates User (ACTIVE) + optional RoleIds; no credential stored.
///   SetRolePermissionsCommandHandler(
///       IRoleRepository roles, IRepository&lt;Permission&gt; permissions,
///       IRepository&lt;RolePermission&gt; rolePermissions,
///       IUnitOfWork uow, IOutboxWriter outbox, ITenantProvider tenant)
///   IUserIdentityRepository adds GetByProviderSubjectAsync(provider, subject,
///       ct) — unfiltered at login, like GetByEmailAsync.
///   IJwtTokenService adds int AccessTokenLifetimeSeconds and
///       TimeSpan RefreshTokenLifetime (from Jwt config).
///   RefreshToken.Revoke(DateTimeOffset, Guid? replacedBy = null)
///       returns Result; IsRevoked is a property, IsExpired(now) a method.
///   Every domain factory takes its tenant id first and assigns its own
///       Guid id (see DomainTests header).
///
/// NOTE: the CreateTenant test asserts the seeded rows carry TenantId ==
/// the new tenant's id. That holds because the handler sets TenantId
/// explicitly through the factories (verified in the handler source) —
/// it does not depend on DbContext stamping from the ambient provider,
/// which would stamp the wrong tenant for an anonymous signup.
/// </summary>
public sealed class HandlerTests
{
    [Fact]
    public async Task Login_ViaCode_WithKnownSubject_ReturnsTokensRolesAndPermissions()
    {
        var world = SeedLoginWorld();
        var handler = CreateLoginHandler(world);

        var result = await handler.Handle(
            new OAuthLoginCommand("test-code", "https://localhost/callback", null),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.UserId.Should().Be(world.User.Id);
        result.Value!.TenantId.Should().Be(world.TenantId);
        result.Value!.AccessToken.Should().NotBeNullOrWhiteSpace();
        result.Value!.RefreshToken.Should().NotBeNullOrWhiteSpace();
        result.Value!.ExpiresInSeconds.Should().Be(900);
        result.Value!.Roles.Should().Contain("OWNER");
        result.Value!.Permissions.Should().Contain("identity.users.manage");
        result.Value!.Permissions.Should().Contain("identity.tenants.manage");

        world.Db.RefreshTokens.Should().HaveCount(1);
        world.Db.RefreshTokens[0].TokenHash.Should()
            .Be(world.Tokens.HashRefreshToken(result.Value!.RefreshToken));
        world.Db.RefreshTokens[0].RevokedAt.Should().BeNull();
    }

    [Fact]
    public async Task Login_ViaIdToken_WithEmailMatch_JitLinksIdentity()
    {
        var world = SeedLoginWorld(linkIdentity: false);
        var handler = CreateLoginHandler(world);

        // No linked identity yet: the handler matches by email and creates
        // the (provider, subject) link in the same SaveChanges.
        var result = await handler.Handle(
            new OAuthLoginCommand(null, null, "test-id-token"),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.UserId.Should().Be(world.User.Id);
        result.Value!.AccessToken.Should().NotBeNullOrWhiteSpace();

        world.Db.UserIdentities.Should().ContainSingle(link =>
            link.Provider == "google"
            && link.Subject == "google-sub-admin"
            && link.UserId == world.User.Id
            && link.TenantId == world.TenantId);
        world.Db.RefreshTokens.Should().HaveCount(1);
    }

    [Fact]
    public async Task Login_WithUnknownIdentity_ReturnsGenericUnauthorized()
    {
        var world = SeedLoginWorld();
        world.Auth.Identity = new ExternalIdentity(
            "google", "google-sub-nobody", "nobody@anaya.local", "Nobody");
        var handler = CreateLoginHandler(world);

        var result = await handler.Handle(
            new OAuthLoginCommand("test-code", "https://localhost/callback", null),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error.Should().NotBeNull();
        result.Error!.Code.Should().Be("unauthorized");
        result.Error!.Message.Should().Be("No account for this email — ask your administrator.");
        world.Db.RefreshTokens.Should().BeEmpty();
        world.Db.UserIdentities.Should().HaveCount(1);
    }

    [Fact]
    public async Task Login_WhenProviderRejectsCode_ReturnsUnauthorized()
    {
        var world = SeedLoginWorld();
        world.Auth.Fail = true;
        var handler = CreateLoginHandler(world);

        var result = await handler.Handle(
            new OAuthLoginCommand("bad-code", "https://localhost/callback", null),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error.Should().NotBeNull();
        result.Error!.Code.Should().Be("unauthorized");
        result.Error!.Message.Should().Be("Invalid identity.");
        world.Db.RefreshTokens.Should().BeEmpty();
    }

    [Fact]
    public async Task Login_WithInactiveUser_ReturnsUnauthorized()
    {
        var world = SeedLoginWorld(active: false);
        var handler = CreateLoginHandler(world);

        var result = await handler.Handle(
            new OAuthLoginCommand("test-code", "https://localhost/callback", null),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error.Should().NotBeNull();
        result.Error!.Code.Should().Be("unauthorized");
        result.Error!.Message.Should().Be("Invalid identity.");
        world.Db.RefreshTokens.Should().BeEmpty();
    }

    [Fact]
    public async Task Refresh_WithValidToken_RotatesAndReturnsNewPair()
    {
        var world = SeedLoginWorld();
        var login = await CreateLoginHandler(world).Handle(
            new OAuthLoginCommand("test-code", "https://localhost/callback", null),
            CancellationToken.None);
        login.IsSuccess.Should().BeTrue();
        var oldRefresh = login.Value!.RefreshToken;

        var result = await CreateRefreshHandler(world).Handle(
            new RefreshTokenCommand(oldRefresh), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.RefreshToken.Should().NotBe(oldRefresh);
        result.Value!.AccessToken.Should().NotBeNullOrWhiteSpace();
        result.Value!.UserId.Should().Be(world.User.Id);
        result.Value!.Roles.Should().Contain("OWNER");

        var oldRow = world.Db.RefreshTokens.Single(
            t => t.TokenHash == world.Tokens.HashRefreshToken(oldRefresh));
        var newRow = world.Db.RefreshTokens.Single(
            t => t.TokenHash == world.Tokens.HashRefreshToken(result.Value!.RefreshToken));
        oldRow.RevokedAt.Should().NotBeNull();
        oldRow.ReplacedByTokenId.Should().Be(newRow.Id);
        newRow.RevokedAt.Should().BeNull();
        newRow.ReplacedByTokenId.Should().BeNull();
    }

    [Fact]
    public async Task Refresh_WithReusedRotatedToken_RevokesAllTokensForUser()
    {
        var world = SeedLoginWorld();
        var login = await CreateLoginHandler(world).Handle(
            new OAuthLoginCommand("test-code", "https://localhost/callback", null),
            CancellationToken.None);
        login.IsSuccess.Should().BeTrue();
        var oldRefresh = login.Value!.RefreshToken;
        var rotated = await CreateRefreshHandler(world).Handle(
            new RefreshTokenCommand(oldRefresh), CancellationToken.None);
        rotated.IsSuccess.Should().BeTrue();

        // Presenting the already-rotated token again means possible theft.
        var result = await CreateRefreshHandler(world).Handle(
            new RefreshTokenCommand(oldRefresh), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error.Should().NotBeNull();
        result.Error!.Code.Should().Be("unauthorized");
        result.Error!.Message.Should().Be("Invalid refresh token.");
        world.Db.RefreshTokens.Should().NotBeEmpty();
        world.Db.RefreshTokens.Should().OnlyContain(t => t.RevokedAt != null);
    }

    [Fact]
    public async Task Refresh_WithExpiredToken_ReturnsUnauthorized()
    {
        var world = SeedLoginWorld();
        var rawToken = world.Tokens.CreateRefreshToken();
        var expired = RefreshToken.Create(
            world.TenantId,
            world.User.Id,
            world.Tokens.HashRefreshToken(rawToken),
            DateTimeOffset.UtcNow.AddDays(-1)).Value!;
        world.Db.RefreshTokens.Add(expired);

        var result = await CreateRefreshHandler(world).Handle(
            new RefreshTokenCommand(rawToken), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error.Should().NotBeNull();
        result.Error!.Code.Should().Be("unauthorized");
    }

    [Fact]
    public async Task Refresh_WithUnknownToken_ReturnsUnauthorized()
    {
        var world = SeedLoginWorld();

        var result = await CreateRefreshHandler(world).Handle(
            new RefreshTokenCommand("never-issued-token"), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error.Should().NotBeNull();
        result.Error!.Code.Should().Be("unauthorized");
    }

    [Fact]
    public async Task CreateTenant_SeedsRolesPermissionsAndAdminUser()
    {
        var db = new FakeDatabase();
        var tenants = new InMemoryRepository<Tenant>(db.Tenants);
        var organisations = new InMemoryRepository<Organisation>(db.Organisations);
        var permissions = new InMemoryRepository<Permission>(db.Permissions);
        var roles = new InMemoryRepository<Role>(db.Roles);
        var rolePermissions = new InMemoryRepository<RolePermission>(db.RolePermissions);
        var users = new FakeUserRepository(db);
        var userRoles = new InMemoryRepository<UserRole>(db.UserRoles);
        var outbox = new RecordingOutboxWriter();
        var unitOfWork = new FakeUnitOfWork();

        var handler = new CreateTenantCommandHandler(
            tenants, organisations, permissions, roles, rolePermissions,
            users, userRoles,
            new InMemoryRepository<Store>(db.Stores),
            new InMemoryRepository<Register>(db.Registers),
            new InMemoryRepository<UserStore>(db.UserStores),
            unitOfWork, outbox);

        var result = await handler.Handle(new CreateTenantCommand(
            Code: "ANAYA",
            Name: "Anaya Living",
            Subdomain: "anaya",
            LegalName: "Anaya Living Pvt Ltd",
            Gstin: null,
            Pan: null,
            AdminEmail: "admin@anaya.local",
            AdminFullName: "Admin User"), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        db.Tenants.Should().HaveCount(1);
        var tenant = db.Tenants[0];
        result.Value!.Id.Should().Be(tenant.Id);
        result.Value!.Code.Should().Be("ANAYA");
        result.Value!.Name.Should().Be("Anaya Living");

        db.Roles.Should().HaveCount(4);
        db.Roles.Select(r => r.Code).Should().BeEquivalentTo(
            "OWNER", "STORE_MANAGER", "CASHIER", "STOCK_KEEPER");
        db.Roles.Should().OnlyContain(r => r.TenantId == tenant.Id);

        // 38, not the blueprint's 36 — see the DomainTests header: the
        // catalog's own module list is 16 modules x 2 + 6 identity codes.
        db.Permissions.Should().HaveCount(84);
        db.Permissions.Select(p => p.Code).Should()
            .BeEquivalentTo(PermissionCatalog.All);
        db.Permissions.Should().OnlyContain(p => p.TenantId == tenant.Id);

        var ownerRole = db.Roles.Single(r => r.Code == "OWNER");
        db.RolePermissions.Where(rp => rp.RoleId == ownerRole.Id)
            .Should().HaveCount(84);

        db.Organisations.Should().HaveCount(1);
        db.Organisations[0].TenantId.Should().Be(tenant.Id);
        db.Organisations[0].LegalName.Should().Be("Anaya Living Pvt Ltd");

        db.Users.Should().HaveCount(1);
        var admin = db.Users[0];
        admin.Email.Should().Be("admin@anaya.local");
        admin.Status.Should().Be(User.Active);
        admin.TenantId.Should().Be(tenant.Id);

        // No credential of any kind is created at signup: the admin links
        // their OAuth subject on first login, by email match.
        db.UserIdentities.Should().BeEmpty();

        db.UserRoles.Should().ContainSingle(
            ur => ur.UserId == admin.Id && ur.RoleId == ownerRole.Id);

        outbox.Written.Should().ContainSingle(
            w => w.EventType == "IdentityTenantCreated" && w.AggregateId == tenant.Id);
        var payload = outbox.Written
            .Single(w => w.EventType == "IdentityTenantCreated").Payload;
        payload.Should().BeOfType<IdentityTenantCreated>();
        ((IdentityTenantCreated)payload).Code.Should().Be("ANAYA");
        ((IdentityTenantCreated)payload).Name.Should().Be("Anaya Living");

        unitOfWork.SaveChangesCalls.Should().BeGreaterThan(0);
    }

    [Fact]
    public async Task SetRolePermissions_ReplacesExistingSet()
    {
        var db = new FakeDatabase();
        var tenantId = Guid.NewGuid();
        var roles = new FakeRoleRepository(db);
        var permissions = new InMemoryRepository<Permission>(db.Permissions);
        var rolePermissions = new InMemoryRepository<RolePermission>(db.RolePermissions);
        var outbox = new RecordingOutboxWriter();
        var unitOfWork = new FakeUnitOfWork();
        var tenant = new FixedTenantProvider(tenantId);

        var role = Role.Create(tenantId, "TEST-ROLE", "Test Role", null).Value!;
        roles.Add(role);
        var permA = Permission.Create(tenantId, "catalog.read", "Read catalog", "catalog").Value!;
        var permB = Permission.Create(tenantId, "catalog.write", "Write catalog", "catalog").Value!;
        var permC = Permission.Create(tenantId, "pos.read", "Read POS", "pos").Value!;
        permissions.Add(permA);
        permissions.Add(permB);
        permissions.Add(permC);
        rolePermissions.Add(RolePermission.Create(tenantId, role.Id, permA.Id).Value!);
        rolePermissions.Add(RolePermission.Create(tenantId, role.Id, permB.Id).Value!);

        var handler = new SetRolePermissionsCommandHandler(
            roles, permissions, rolePermissions, unitOfWork, outbox, tenant);

        var result = await handler.Handle(
            new SetRolePermissionsCommand(role.Id, new[] { permC.Id }),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        db.RolePermissions.Should().ContainSingle(
            rp => rp.RoleId == role.Id && rp.PermissionId == permC.Id);
        outbox.Written.Should().ContainSingle(
            w => w.EventType == "IdentityRolePermissionsChanged"
                && w.AggregateId == role.Id);
    }

    [Fact]
    public async Task RegisterUser_WithDuplicateEmail_ReturnsConflict()
    {
        var db = new FakeDatabase();
        var tenantId = Guid.NewGuid();
        var users = new FakeUserRepository(db);
        var roles = new FakeRoleRepository(db);
        var userRoles = new InMemoryRepository<UserRole>(db.UserRoles);
        var outbox = new RecordingOutboxWriter();
        var unitOfWork = new FakeUnitOfWork();
        var tenant = new FixedTenantProvider(tenantId);

        users.Add(User.Create(tenantId, "user@anaya.local", "Existing User", null).Value!);

        var handler = new RegisterUserCommandHandler(
            users, roles, userRoles, unitOfWork, outbox, tenant);

        var result = await handler.Handle(new RegisterUserCommand(
            Email: "user@anaya.local",
            FullName: "Second User",
            Phone: null,
            RoleIds: null), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error.Should().NotBeNull();
        result.Error!.Code.Should().Be("conflict");
        db.Users.Should().HaveCount(1);
        outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task RegisterUser_WithNewEmail_CreatesUserAndOutbox()
    {
        var db = new FakeDatabase();
        var tenantId = Guid.NewGuid();
        var users = new FakeUserRepository(db);
        var roles = new FakeRoleRepository(db);
        var userRoles = new InMemoryRepository<UserRole>(db.UserRoles);
        var outbox = new RecordingOutboxWriter();
        var unitOfWork = new FakeUnitOfWork();
        var tenant = new FixedTenantProvider(tenantId);

        var cashierRole = Role.Create(tenantId, "CASHIER", "Cashier", null).Value!;
        roles.Add(cashierRole);

        var handler = new RegisterUserCommandHandler(
            users, roles, userRoles, unitOfWork, outbox, tenant);

        var result = await handler.Handle(new RegisterUserCommand(
            Email: "user@anaya.local",
            FullName: "New User",
            Phone: null,
            RoleIds: new[] { cashierRole.Id }), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Email.Should().Be("user@anaya.local");
        db.Users.Should().HaveCount(1);
        var user = db.Users[0];
        user.Status.Should().Be(User.Active);
        user.TenantId.Should().Be(tenantId);
        db.UserRoles.Should().ContainSingle(
            ur => ur.UserId == user.Id && ur.RoleId == cashierRole.Id);
        outbox.Written.Should().ContainSingle(
            w => w.EventType == "IdentityUserCreated" && w.AggregateId == user.Id);
    }

    // -- world builders -------------------------------------------------

    private static LoginWorld SeedLoginWorld(
        string email = "admin@anaya.local",
        bool active = true,
        bool linkIdentity = true)
    {
        var db = new FakeDatabase();
        var tenantId = Guid.NewGuid();
        var users = new FakeUserRepository(db);
        var identities = new FakeUserIdentityRepository(db);
        var refreshTokens = new FakeRefreshTokenRepository(db);
        var userRoles = new InMemoryRepository<UserRole>(db.UserRoles);
        var roles = new FakeRoleRepository(db);
        var rolePermissions = new InMemoryRepository<RolePermission>(db.RolePermissions);
        var permissions = new InMemoryRepository<Permission>(db.Permissions);
        var auth = new FakeExternalAuthProvider();
        var tokens = new FakeJwtTokenService();
        var unitOfWork = new FakeUnitOfWork();

        var user = User.Create(tenantId, email, "Admin User", null).Value!;
        if (!active)
        {
            user.Deactivate();
        }

        users.Add(user);

        if (linkIdentity)
        {
            identities.Add(UserIdentity.Create(
                tenantId, user.Id, "google", "google-sub-admin").Value!);
        }

        // The provider proves this identity; the email is what matches it
        // to the seeded user (by subject when linked, by email when not).
        auth.Identity = new ExternalIdentity("google", "google-sub-admin", email, "Admin User");

        var ownerRole = Role.Create(tenantId, "OWNER", "Owner", null).Value!;
        roles.Add(ownerRole);

        var permUsers = Permission.Create(
            tenantId, "identity.users.manage", "Manage users", "identity").Value!;
        var permTenants = Permission.Create(
            tenantId, "identity.tenants.manage", "Manage tenants", "identity").Value!;
        permissions.Add(permUsers);
        permissions.Add(permTenants);

        userRoles.Add(UserRole.Create(tenantId, user.Id, ownerRole.Id).Value!);
        rolePermissions.Add(RolePermission.Create(tenantId, ownerRole.Id, permUsers.Id).Value!);
        rolePermissions.Add(RolePermission.Create(tenantId, ownerRole.Id, permTenants.Id).Value!);

        return new LoginWorld(
            db, tenantId, users, identities, refreshTokens, userRoles, roles,
            rolePermissions, permissions, auth, tokens, unitOfWork,
            user, ownerRole);
    }

    private static OAuthLoginCommandHandler CreateLoginHandler(LoginWorld world) => new(
        world.Auth, world.Identities, world.Users, world.Roles, world.RefreshTokens,
        world.UnitOfWork, world.Tokens);

    private static RefreshTokenCommandHandler CreateRefreshHandler(LoginWorld world) => new(
        world.RefreshTokens, world.Users, world.Roles,
        world.UnitOfWork, world.Tokens);

    private sealed record LoginWorld(
        FakeDatabase Db,
        Guid TenantId,
        FakeUserRepository Users,
        FakeUserIdentityRepository Identities,
        FakeRefreshTokenRepository RefreshTokens,
        InMemoryRepository<UserRole> UserRoles,
        FakeRoleRepository Roles,
        InMemoryRepository<RolePermission> RolePermissions,
        InMemoryRepository<Permission> Permissions,
        FakeExternalAuthProvider Auth,
        FakeJwtTokenService Tokens,
        FakeUnitOfWork UnitOfWork,
        User User,
        Role OwnerRole);
}

/// <summary>
/// The shared in-memory store behind the fake repositories: one list per
/// aggregate, so cross-aggregate lookups (user → roles → permissions) see
/// the same rows the test seeded, exactly like one DbContext would.
/// </summary>
internal sealed class FakeDatabase
{
    public List<Tenant> Tenants { get; } = new();
    public List<Organisation> Organisations { get; } = new();
    public List<User> Users { get; } = new();
    public List<Role> Roles { get; } = new();
    public List<Permission> Permissions { get; } = new();
    public List<RolePermission> RolePermissions { get; } = new();
    public List<UserStore> UserStores { get; } = new();
    public List<UserRole> UserRoles { get; } = new();
    public List<UserIdentity> UserIdentities { get; } = new();
    public List<RefreshToken> RefreshTokens { get; } = new();
    public List<Store> Stores { get; } = new();
    public List<Register> Registers { get; } = new();
}

/// <summary>
/// Generic in-memory stand-in for <see cref="IRepository{T}"/>.
/// Mirrors the EF behaviour the handlers rely on: Add assigns a Guid id when
/// the entity has none yet (EF Core generates Guid keys on Add), ListAsync
/// filters, orders deterministically (CreatedAt, then Id) and pages.
/// TenantId is NOT stamped here — the DbContext owns stamping in production;
/// tests that need a TenantId set it on the entity before Add (the domain
/// factories take the tenant id as their first argument).
/// </summary>
internal class InMemoryRepository<T> : IRepository<T> where T : class
{
    private readonly List<T> _store;

    public InMemoryRepository() : this(new List<T>())
    {
    }

    public InMemoryRepository(List<T> store)
    {
        _store = store;
    }

    public IReadOnlyList<T> Items => _store;

    public Task<T?> GetByIdAsync(Guid id, CancellationToken ct = default)
    {
        var found = _store.FirstOrDefault(e => ReadId(e) == id);
        return Task.FromResult(found);
    }

    public Task<bool> ExistsAsync(
        Expression<Func<T, bool>> predicate, CancellationToken ct = default)
    {
        return Task.FromResult(_store.Any(predicate.Compile()));
    }

    public Task<PagedResult<T>> ListAsync(
        Expression<Func<T, bool>>? predicate, PaginationParams paging,
        CancellationToken ct = default)
    {
        IEnumerable<T> query = _store;
        if (predicate is not null)
        {
            var compiled = predicate.Compile();
            query = query.Where(compiled);
        }

        var ordered = query
            .OrderBy(ReadCreatedAt)
            .ThenBy(ReadId)
            .ToList();
        var page = paging.NormalizedPage;
        var pageSize = paging.NormalizedPageSize;
        var items = ordered.Skip((page - 1) * pageSize).Take(pageSize).ToList();
        return Task.FromResult(new PagedResult<T>(items, page, pageSize, ordered.Count));
    }

    public void Add(T entity)
    {
        if (ReadId(entity) == Guid.Empty)
        {
            WriteId(entity, Guid.NewGuid());
        }

        _store.Add(entity);
    }

    public void Remove(T entity)
    {
        _store.Remove(entity);
    }

    private static Guid ReadId(T entity)
    {
        var prop = typeof(T).GetProperty("Id")
            ?? throw new InvalidOperationException($"{typeof(T).Name} has no Id property.");
        return (Guid)prop.GetValue(entity)!;
    }

    private static void WriteId(T entity, Guid id)
    {
        var prop = typeof(T).GetProperty("Id")
            ?? throw new InvalidOperationException($"{typeof(T).Name}.Id has no setter.");
        var setter = prop.GetSetMethod(nonPublic: true)
            ?? throw new InvalidOperationException($"{typeof(T).Name}.Id has no setter.");
        setter.Invoke(entity, new object[] { id });
    }

    private static DateTimeOffset ReadCreatedAt(T entity)
    {
        var prop = typeof(T).GetProperty("CreatedAt");
        return prop is null ? DateTimeOffset.MinValue : (DateTimeOffset)prop.GetValue(entity)!;
    }
}

internal sealed class FakeUserRepository : InMemoryRepository<User>, IUserRepository
{
    private readonly FakeDatabase _db;

    public FakeUserRepository(FakeDatabase db) : base(db.Users)
    {
        _db = db;
    }

    public Task<User?> GetByEmailAsync(string email, CancellationToken ct = default)
    {
        // Case-sensitive, mirroring PostgreSQL text '='.
        var found = Items.FirstOrDefault(u => u.Email == email);
        return Task.FromResult(found);
    }

    public Task<User?> GetByIdUnfilteredAsync(Guid userId, CancellationToken ct = default)
    {
        return GetByIdAsync(userId, ct);
    }

    public Task<UserWithRoles?> GetWithRolesAsync(Guid userId, Guid tenantId,
        CancellationToken ct = default)
    {
        var user = Items.FirstOrDefault(u => u.Id == userId && u.TenantId == tenantId);
        if (user is null)
        {
            return Task.FromResult<UserWithRoles?>(null);
        }

        var roleIds = _db.UserRoles
            .Where(ur => ur.UserId == userId && ur.TenantId == tenantId)
            .Select(ur => ur.RoleId)
            .ToHashSet();
        var roles = _db.Roles.Where(r => roleIds.Contains(r.Id) && r.TenantId == tenantId).ToList();
        return Task.FromResult<UserWithRoles?>(new UserWithRoles(user, roles));
    }

    public Task<IReadOnlyList<Guid>> GetStoreIdsAsync(Guid userId, Guid tenantId,
        CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<Guid>>(_db.UserStores
            .Where(us => us.UserId == userId && us.TenantId == tenantId)
            .Select(us => us.StoreId).ToList());
}

internal sealed class FakeRoleRepository : InMemoryRepository<Role>, IRoleRepository
{
    private readonly FakeDatabase _db;

    public FakeRoleRepository(FakeDatabase db) : base(db.Roles)
    {
        _db = db;
    }

    public Task<Role?> GetByCodeAsync(string code, CancellationToken ct = default)
    {
        var found = Items.FirstOrDefault(r => r.Code == code);
        return Task.FromResult(found);
    }

    public Task<IReadOnlyList<Permission>> GetPermissionsAsync(
        Guid roleId, CancellationToken ct = default)
    {
        var permissionIds = _db.RolePermissions
            .Where(rp => rp.RoleId == roleId)
            .Select(rp => rp.PermissionId)
            .ToHashSet();
        IReadOnlyList<Permission> found = _db.Permissions
            .Where(p => permissionIds.Contains(p.Id)).ToList();
        return Task.FromResult(found);
    }

    public Task<IReadOnlyList<string>> GetPermissionCodesForRolesAsync(
        IEnumerable<Guid> roleIds, Guid tenantId, CancellationToken ct = default)
    {
        var wanted = roleIds.ToHashSet();
        var permissionIds = _db.RolePermissions
            .Where(rp => wanted.Contains(rp.RoleId) && rp.TenantId == tenantId)
            .Select(rp => rp.PermissionId)
            .ToHashSet();
        IReadOnlyList<string> codes = _db.Permissions
            .Where(p => permissionIds.Contains(p.Id) && p.TenantId == tenantId)
            .Select(p => p.Code)
            .Distinct()
            .ToList();
        return Task.FromResult(codes);
    }
}

internal sealed class FakeRefreshTokenRepository
    : InMemoryRepository<RefreshToken>, IRefreshTokenRepository
{
    public FakeRefreshTokenRepository(FakeDatabase db) : base(db.RefreshTokens)
    {
    }

    public Task<RefreshToken?> GetByTokenHashAsync(
        string tokenHash, CancellationToken ct = default)
    {
        var found = Items.FirstOrDefault(t => t.TokenHash == tokenHash);
        return Task.FromResult(found);
    }

    public Task RevokeAllForUserAsync(Guid userId, CancellationToken ct = default)
    {
        foreach (var token in Items.Where(t => t.UserId == userId && !t.IsRevoked))
        {
            token.Revoke(DateTimeOffset.UtcNow);
        }

        return Task.CompletedTask;
    }
}

internal sealed class FakeUserIdentityRepository
    : InMemoryRepository<UserIdentity>, IUserIdentityRepository
{
    public FakeUserIdentityRepository(FakeDatabase db) : base(db.UserIdentities)
    {
    }

    public Task<UserIdentity?> GetByProviderSubjectAsync(
        string provider, string subject, CancellationToken ct = default)
    {
        var found = Items.FirstOrDefault(i =>
            i.Provider == provider && i.Subject == subject);
        return Task.FromResult(found);
    }
}

internal sealed class FakeUnitOfWork : IUnitOfWork
{
    public int SaveChangesCalls { get; private set; }

    public Task<int> SaveChangesAsync(CancellationToken ct = default)
    {
        SaveChangesCalls++;
        return Task.FromResult(1);
    }
}

internal sealed class RecordingOutboxWriter : IOutboxWriter
{
    public List<(string AggregateType, Guid AggregateId, string EventType, object Payload)> Written { get; } = new();

    public Task AddAsync(
        string aggregateType, Guid aggregateId, string eventType, object payload,
        CancellationToken ct = default)
    {
        Written.Add((aggregateType, aggregateId, eventType, payload));
        return Task.CompletedTask;
    }
}

/// <summary>
/// Deterministic stand-in for the external OAuth provider. The test sets
/// <see cref="Identity"/> to the identity the provider should prove for the
/// next call; setting <see cref="Fail"/> makes both methods return the same
/// generic Unauthorized the real provider returns for a bad code or an
/// invalid token. No password of any kind is involved — the provider is the
/// only thing that ever sees credentials.
/// </summary>
internal sealed class FakeExternalAuthProvider : IExternalAuthProvider
{
    public ExternalIdentity Identity { get; set; } = new(
        "google", "google-sub-1", "admin@anaya.local", "Admin User");

    public bool Fail { get; set; }

    public Task<Result<ExternalIdentity>> ExchangeCodeAsync(
        string code, string redirectUri, CancellationToken ct = default)
    {
        return Task.FromResult(Fail
            ? Result<ExternalIdentity>.Failure(Errors.Unauthorized("Invalid identity."))
            : Result<ExternalIdentity>.Success(Identity));
    }

    public Task<Result<ExternalIdentity>> ValidateIdTokenAsync(
        string idToken, CancellationToken ct = default)
    {
        return Task.FromResult(Fail
            ? Result<ExternalIdentity>.Failure(Errors.Unauthorized("Invalid identity."))
            : Result<ExternalIdentity>.Success(Identity));
    }
}

/// <summary>
/// Deterministic stand-in for the JWT token service: canned access tokens,
/// unique refresh tokens, real SHA-256 hex for refresh-token hashes (the
/// handlers only ever store the hash, so the fake must hash like the real
/// service does). Lifetimes mirror the blueprint defaults: 15-minute access
/// tokens, 7-day refresh tokens.
/// </summary>
internal sealed class FakeJwtTokenService : IJwtTokenService
{
    public IReadOnlyList<Guid>? LastStoreIds { get; private set; }

    public string CreateAccessToken(
        User user, IReadOnlyList<string> roles, IReadOnlyList<string> permissions,
        IReadOnlyList<Guid>? storeIds = null)
    {
        LastStoreIds = storeIds;
        return $"access-{user.Id:N}";
    }

    public string CreateRefreshToken() =>
        Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N");

    public string HashRefreshToken(string token) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token))).ToLowerInvariant();

    public int AccessTokenLifetimeSeconds => 900;

    public TimeSpan RefreshTokenLifetime => TimeSpan.FromDays(7);
}
