using Anaya.Identity.Application.Repositories;
using Anaya.Identity.Domain;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Identity.Infrastructure.Repositories;

/// <summary>Aggregate repository for users.</summary>
public sealed class UserRepository : EfRepository<User>, IUserRepository
{
    public UserRepository(IdentityDbContext db)
        : base(db)
    {
    }

    // Login happens before any tenant is known: the email is globally unique, so
    // the lookup must ignore the tenant query filter, or users of any tenant
    // other than the current (default) one would never be found.
    public async Task<User?> GetByEmailAsync(string email, CancellationToken ct = default)
    {
        return await Db.Users
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(u => u.Email == email, ct);
    }

    // Same reason as GetByEmailAsync: the refresh handler runs anonymous, and
    // the token being presented belongs to a tenant unknown at request time.
    public async Task<User?> GetByIdUnfilteredAsync(Guid userId, CancellationToken ct = default)
    {
        return await Db.Users
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(u => u.Id == userId, ct);
    }

    // IgnoreQueryFilters + explicit tenant match, mirroring GetStoreIdsAsync:
    // login/refresh are anonymous, so the ambient tenant is the default one
    // and a filtered load found neither the user nor their roles for any
    // real tenant (empty roles/permissions in the minted token, 2026-12-20).
    // The Domain entities carry no navigation properties, so roles are
    // composed here from the UserRole junction table instead of an Include.
    public async Task<UserWithRoles?> GetWithRolesAsync(Guid userId, Guid tenantId,
        CancellationToken ct = default)
    {
        var user = await Db.Users.IgnoreQueryFilters()
            .FirstOrDefaultAsync(u => u.Id == userId && u.TenantId == tenantId, ct);
        if (user is null)
        {
            return null;
        }

        var roleIds = await Db.UserRoles.IgnoreQueryFilters()
            .Where(ur => ur.UserId == userId && ur.TenantId == tenantId)
            .Select(ur => ur.RoleId)
            .ToListAsync(ct);
        IReadOnlyList<Role> roles = roleIds.Count == 0
            ? []
            : await Db.Roles.IgnoreQueryFilters()
                .Where(r => roleIds.Contains(r.Id) && r.TenantId == tenantId)
                .ToListAsync(ct);
        return new UserWithRoles(user, roles);
    }

    public async Task<IReadOnlyList<Guid>> GetStoreIdsAsync(Guid userId, Guid tenantId,
        CancellationToken ct = default)
    {
        return await Db.UserStores.IgnoreQueryFilters()
            .Where(us => us.UserId == userId && us.TenantId == tenantId)
            .Select(us => us.StoreId)
            .ToListAsync(ct);
    }
}
