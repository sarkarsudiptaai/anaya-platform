using Anaya.Identity.Domain;
using Anaya.Identity.Infrastructure;
using Anaya.Identity.Infrastructure.Repositories;
using Anaya.Shared.Kernel;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Anaya.Identity.Tests;

/// <summary>
/// Regression for the live 2026-12-20 login bug: OAuth login/refresh are
/// anonymous, so the ambient tenant is the configured default, not the
/// user's tenant. Role/permission loads were tenant-filtered and silently
/// returned nothing, minting tokens with empty roles/permissions for every
/// real tenant. The repositories now take the tenant explicitly and bypass
/// the query filter (mirroring GetStoreIdsAsync).
/// EF-level, against PostgreSQL (RequiresPostgres): rows seeded under the
/// fixture tenant, read back through a context whose ambient tenant is a
/// different (default-like) tenant.
/// </summary>
public sealed class LoginRolesDbTests : IClassFixture<TestFixture>
{
    private readonly TestFixture _fixture;

    public LoginRolesDbTests(TestFixture fixture) => _fixture = fixture;

    [RequiresPostgres]
    public async Task GetWithRoles_And_PermissionCodes_UnderForeignAmbientTenant_ReturnRows()
    {
        var tenantId = _fixture.TenantId;
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var user = User.Create(tenantId, $"login-roles-{suffix}@anaya.example", "Login Roles", null).Value!;
        var role = Role.Create(tenantId, $"OWNER-{suffix}", "Owner", null).Value!;
        var permission = Permission.Create(tenantId, $"identity.test.{suffix}", "Test", "identity").Value!;

        await using (var seed = _fixture.CreateDbContext())
        {
            seed.Users.Add(user);
            seed.Roles.Add(role);
            seed.Permissions.Add(permission);
            seed.UserRoles.Add(UserRole.Create(tenantId, user.Id, role.Id).Value!);
            seed.RolePermissions.Add(RolePermission.Create(tenantId, role.Id, permission.Id).Value!);
            await seed.SaveChangesAsync();
        }

        // Anonymous login shape: ambient tenant is NOT the user's tenant.
        var options = new DbContextOptionsBuilder<IdentityDbContext>()
            .UseNpgsql(_fixture.ConnectionString)
            .Options;
        await using var db = new IdentityDbContext(
            options, new FixedTenantProvider(Guid.NewGuid()));
        var users = new UserRepository(db);
        var roles = new RoleRepository(db);

        var withRoles = await users.GetWithRolesAsync(user.Id, tenantId);
        withRoles.Should().NotBeNull();
        withRoles!.Roles.Select(r => r.Code).Should().Contain(role.Code);

        var codes = await roles.GetPermissionCodesForRolesAsync(
            withRoles.Roles.Select(r => r.Id), tenantId);
        codes.Should().Contain(permission.Code);

        // Explicit tenant still scopes: a wrong tenant sees nothing.
        (await users.GetWithRolesAsync(user.Id, Guid.NewGuid())).Should().BeNull();
        (await roles.GetPermissionCodesForRolesAsync(
            withRoles.Roles.Select(r => r.Id), Guid.NewGuid())).Should().BeEmpty();
    }
}
