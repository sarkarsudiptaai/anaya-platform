using Anaya.Identity.Application.Repositories;
using Anaya.Identity.Domain;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Identity.Infrastructure.Repositories;

/// <summary>Aggregate repository for external OAuth identities.</summary>
public sealed class UserIdentityRepository : EfRepository<UserIdentity>, IUserIdentityRepository
{
    public UserIdentityRepository(IdentityDbContext db)
        : base(db)
    {
    }

    // Login happens before any tenant is known, so the identity lookup must
    // ignore the tenant query filter, or identities of users in any tenant
    // other than the current (default) one would never be found.
    public async Task<UserIdentity?> GetByProviderSubjectAsync(string provider, string subject,
        CancellationToken ct = default)
    {
        return await Db.UserIdentities
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(i => i.Provider == provider && i.Subject == subject, ct);
    }
}
