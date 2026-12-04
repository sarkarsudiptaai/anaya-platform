using Anaya.Identity.Domain;

namespace Anaya.Identity.Application.Repositories;

public interface IRefreshTokenRepository : IRepository<RefreshToken>
{
    /// <summary>
    /// Looks a refresh token up by its hash. Refresh is anonymous, so this MUST
    /// bypass the tenant query filter (the implementation uses
    /// <c>IgnoreQueryFilters</c>); the token row itself carries the tenant.
    /// </summary>
    Task<RefreshToken?> GetByTokenHashAsync(string tokenHash, CancellationToken ct = default);

    /// <summary>
    /// Marks every refresh token of a user revoked (reuse detection: presenting
    /// an already-rotated token means possible theft).
    /// </summary>
    Task RevokeAllForUserAsync(Guid userId, CancellationToken ct = default);
}
