using Anaya.Identity.Application.Repositories;
using Anaya.Identity.Domain;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Identity.Infrastructure.Repositories;

/// <summary>Aggregate repository for refresh tokens.</summary>
public sealed class RefreshTokenRepository : EfRepository<RefreshToken>, IRefreshTokenRepository
{
    public RefreshTokenRepository(IdentityDbContext db)
        : base(db)
    {
    }

    // Refresh happens before any tenant is known: the token hash lookup must
    // ignore the tenant query filter, or tokens issued under any tenant other
    // than the current (default) one would never be found.
    public async Task<RefreshToken?> GetByTokenHashAsync(string tokenHash, CancellationToken ct = default)
    {
        return await Db.RefreshTokens
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(t => t.TokenHash == tokenHash, ct);
    }

    // Reuse detection (a rotated token presented again) revokes every token for
    // the user. Rows are marked and left for the handler's single SaveChanges —
    // this method never saves by itself. Revoke cannot fail here: the query
    // above only loads tokens with RevokedAt == null.
    public async Task RevokeAllForUserAsync(Guid userId, CancellationToken ct = default)
    {
        var now = DateTimeOffset.UtcNow;
        var tokens = await Db.RefreshTokens
            .IgnoreQueryFilters()
            .Where(t => t.UserId == userId && t.RevokedAt == null)
            .ToListAsync(ct);
        foreach (var token in tokens)
        {
            token.Revoke(now);
        }
    }
}
