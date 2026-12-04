using Anaya.Identity.Domain;

namespace Anaya.Identity.Application.Repositories;

public interface IUserIdentityRepository : IRepository<UserIdentity>
{
    /// <summary>
    /// Looks an external identity up by provider + subject. At login there is
    /// no authenticated tenant yet, so this MUST bypass the tenant query filter
    /// (the implementation uses <c>IgnoreQueryFilters</c>).
    /// </summary>
    Task<UserIdentity?> GetByProviderSubjectAsync(string provider, string subject,
        CancellationToken ct = default);
}
