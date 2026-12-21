using Anaya.Identity.Application.Repositories;
using Anaya.Identity.Domain;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Identity.Infrastructure.Repositories;

/// <summary>Aggregate repository for roles. Role codes are unique per tenant, so the normal tenant-filtered lookup applies.</summary>
public sealed class RoleRepository : EfRepository<Role>, IRoleRepository
{
    public RoleRepository(IdentityDbContext db)
        : base(db)
    {
    }

    public async Task<Role?> GetByCodeAsync(string code, CancellationToken ct = default)
    {
        return await Db.Roles.FirstOrDefaultAsync(r => r.Code == code, ct);
    }

    // Tenant-filtered. The Domain entities carry no navigation properties, so
    // permissions are composed here from the RolePermission junction table.
    public async Task<IReadOnlyList<Permission>> GetPermissionsAsync(Guid roleId, CancellationToken ct = default)
    {
        var permissionIds = await Db.RolePermissions
            .Where(rp => rp.RoleId == roleId)
            .Select(rp => rp.PermissionId)
            .ToListAsync(ct);
        if (permissionIds.Count == 0)
        {
            return [];
        }

        return await Db.Permissions.Where(p => permissionIds.Contains(p.Id)).ToListAsync(ct);
    }

    // IgnoreQueryFilters + explicit tenant match (see GetWithRolesAsync):
    // anonymous login/refresh run under the default tenant. Distinct codes
    // only — a permission granted through two roles must appear once in the
    // token's perm claims.
    public async Task<IReadOnlyList<string>> GetPermissionCodesForRolesAsync(IEnumerable<Guid> roleIds,
        Guid tenantId, CancellationToken ct = default)
    {
        var ids = roleIds.ToList();
        if (ids.Count == 0)
        {
            return [];
        }

        var permissionIds = await Db.RolePermissions.IgnoreQueryFilters()
            .Where(rp => ids.Contains(rp.RoleId) && rp.TenantId == tenantId)
            .Select(rp => rp.PermissionId)
            .Distinct()
            .ToListAsync(ct);
        if (permissionIds.Count == 0)
        {
            return [];
        }

        return await Db.Permissions.IgnoreQueryFilters()
            .Where(p => permissionIds.Contains(p.Id) && p.TenantId == tenantId)
            .Select(p => p.Code)
            .Distinct()
            .ToListAsync(ct);
    }
}
