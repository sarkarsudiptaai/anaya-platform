using Anaya.Identity.Domain;

namespace Anaya.Identity.Application.Repositories;

/// <summary>A user together with the roles assigned to them (no navigation properties on the domain entities).</summary>
public sealed record UserWithRoles(User User, IReadOnlyList<Role> Roles);

public interface IUserRepository : IRepository<User>
{
    /// <summary>
    /// Looks a user up by email. Email is globally unique and at login there is
    /// no authenticated tenant yet, so this MUST bypass the tenant query filter
    /// (the implementation uses <c>IgnoreQueryFilters</c>).
    /// </summary>
    Task<User?> GetByEmailAsync(string email, CancellationToken ct = default);

    /// <summary>
    /// Loads a user by id bypassing the tenant query filter. Needed by the
    /// refresh handler: the token being presented belongs to a tenant that is
    /// unknown at request time (the request is anonymous).
    /// </summary>
    Task<User?> GetByIdUnfilteredAsync(Guid userId, CancellationToken ct = default);

    /// <summary>Loads a user with the roles assigned to them, bypassing the
    /// tenant filter and matching <paramref name="tenantId"/> explicitly —
    /// the anonymous login/refresh paths run under the default tenant, so a
    /// filtered load silently returned no roles for every real tenant
    /// (found live 2026-12-20). Mirrors <see cref="GetStoreIdsAsync"/>.</summary>
    Task<UserWithRoles?> GetWithRolesAsync(Guid userId, Guid tenantId,
        CancellationToken ct = default);

    /// <summary>Store ids assigned to the user (UserStore), bypassing the
    /// tenant filter for the anonymous login/refresh paths; the tenant id is
    /// matched explicitly. Minted into store_id JWT claims (Slice 3).</summary>
    Task<IReadOnlyList<Guid>> GetStoreIdsAsync(Guid userId, Guid tenantId,
        CancellationToken ct = default);
}
