using Anaya.Identity.Domain;

namespace Anaya.Identity.Application.Repositories;

public interface IRoleRepository : IRepository<Role>
{
    Task<Role?> GetByCodeAsync(string code, CancellationToken ct = default);

    /// <summary>All permissions granted to one role (tenant-filtered).</summary>
    Task<IReadOnlyList<Permission>> GetPermissionsAsync(Guid roleId, CancellationToken ct = default);

    /// <summary>
    /// The distinct permission codes granted to any of the given roles,
    /// bypassing the tenant filter and matching <paramref name="tenantId"/>
    /// explicitly (anonymous login/refresh run under the default tenant —
    /// a filtered load minted tokens with no perm claims, found live
    /// 2026-12-20). Used to build the <c>perm</c> claims of an access token.
    /// </summary>
    Task<IReadOnlyList<string>> GetPermissionCodesForRolesAsync(IEnumerable<Guid> roleIds,
        Guid tenantId, CancellationToken ct = default);
}
