using Anaya.Identity.Domain;

namespace Anaya.Identity.Application.Repositories;

public interface IRoleRepository : IRepository<Role>
{
    Task<Role?> GetByCodeAsync(string code, CancellationToken ct = default);

    /// <summary>All permissions granted to one role (tenant-filtered).</summary>
    Task<IReadOnlyList<Permission>> GetPermissionsAsync(Guid roleId, CancellationToken ct = default);

    /// <summary>
    /// The distinct permission codes granted to any of the given roles
    /// (tenant-filtered). Used to build the <c>perm</c> claims of an access token.
    /// </summary>
    Task<IReadOnlyList<string>> GetPermissionCodesForRolesAsync(IEnumerable<Guid> roleIds,
        CancellationToken ct = default);
}
