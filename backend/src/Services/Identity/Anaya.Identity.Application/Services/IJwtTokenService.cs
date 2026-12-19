using Anaya.Identity.Domain;

namespace Anaya.Identity.Application.Services;

/// <summary>
/// JWT minting for the custom auth (blueprint section 7). The Infrastructure
/// implementation uses <c>System.IdentityModel.Tokens.Jwt</c> with an HMAC-SHA256
/// signing key. Access-token claims: <c>sub</c> = user id, <c>tenant_id</c>,
/// <c>email</c>, <c>name</c>, <c>role</c> (repeated), <c>perm</c> (repeated),
/// <c>store_id</c> (repeated UserStore assignments — Slice 3 store scoping).
/// Only the SHA-256 hash of a refresh token is ever stored.
/// </summary>
public interface IJwtTokenService
{
    string CreateAccessToken(User user, IReadOnlyList<string> roles, IReadOnlyList<string> permissions,
        IReadOnlyList<Guid>? storeIds = null);

    /// <summary>64 random bytes, Base64Url — the raw token, shown to the caller once.</summary>
    string CreateRefreshToken();

    /// <summary>SHA-256 hex of the token — the only form that is stored.</summary>
    string HashRefreshToken(string token);

    /// <summary>
    /// Access-token lifetime in seconds, from <c>Jwt:AccessTokenMinutes</c> config
    /// (15 minutes). Surfaced here so handlers can report it in
    /// <c>AuthResponse.ExpiresInSeconds</c> without reading config themselves.
    /// </summary>
    int AccessTokenLifetimeSeconds { get; }

    /// <summary>
    /// Refresh-token lifetime, from <c>Jwt:RefreshTokenDays</c> config (7 days).
    /// Surfaced here so handlers can set <c>RefreshToken.ExpiresAt</c> without
    /// hard-coding the value or reading config themselves.
    /// </summary>
    TimeSpan RefreshTokenLifetime { get; }
}
