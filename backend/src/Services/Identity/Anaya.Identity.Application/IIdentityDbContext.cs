using Anaya.Identity.Domain;
using Anaya.Shared.Kernel;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Identity.Application;

/// <summary>
/// The slice of the identity DbContext the application handlers need.
/// Defined here (not in Infrastructure) so Application never references Infrastructure:
/// the concrete <c>IdentityDbContext</c> implements this interface, and an
/// Application -&gt; Infrastructure project reference would be circular.
/// </summary>
public interface IIdentityDbContext
{
    DbSet<Tenant> Tenants { get; }
    DbSet<Organisation> Organisations { get; }
    DbSet<Region> Regions { get; }
    DbSet<Store> Stores { get; }
    DbSet<Register> Registers { get; }
    DbSet<User> Users { get; }
    DbSet<Role> Roles { get; }
    DbSet<Permission> Permissions { get; }
    DbSet<RolePermission> RolePermissions { get; }
    DbSet<UserRole> UserRoles { get; }
    DbSet<UserStore> UserStores { get; }
    DbSet<ApprovalLimit> ApprovalLimits { get; }
    DbSet<UserIdentity> UserIdentities { get; }
    DbSet<RefreshToken> RefreshTokens { get; }
    DbSet<OutboxEvent> OutboxEvents { get; }
    DbSet<InboxEvent> InboxEvents { get; }

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}
