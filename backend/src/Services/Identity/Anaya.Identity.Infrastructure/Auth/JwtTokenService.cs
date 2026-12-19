using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Anaya.Identity.Application.Services;
using Anaya.Identity.Domain;
using Microsoft.Extensions.Configuration;
using Microsoft.IdentityModel.Tokens;

namespace Anaya.Identity.Infrastructure.Auth;

/// <summary>
/// JWT minting for the custom auth in this service (HMAC-SHA256, symmetric key).
/// Access-token claims: sub = user id, tenant_id, email, role (repeated),
/// perm (repeated permission codes). The refresh token is an opaque 64-byte
/// random value; only its SHA-256 hash is stored (see
/// <see cref="IJwtTokenService.HashRefreshToken"/>).
/// </summary>
public sealed class JwtTokenService : IJwtTokenService
{
    internal const int MinSigningKeyLength = 32;

    private readonly string _signingKey;
    private readonly string _issuer;
    private readonly string _audience;
    private readonly int _accessTokenMinutes;
    private readonly int _refreshTokenDays;

    /// <summary>Access-token lifetime in seconds, from Jwt:AccessTokenMinutes (15).</summary>
    public int AccessTokenLifetimeSeconds => _accessTokenMinutes * 60;

    /// <summary>Refresh-token lifetime, from Jwt:RefreshTokenDays (7).</summary>
    public TimeSpan RefreshTokenLifetime => TimeSpan.FromDays(_refreshTokenDays);

    public JwtTokenService(IConfiguration config)
    {
        _signingKey = ValidateSigningKey(config["Jwt:SigningKey"]);
        _issuer = config["Jwt:Issuer"] ?? "";
        _audience = config["Jwt:Audience"] ?? "";
        _accessTokenMinutes = int.TryParse(config["Jwt:AccessTokenMinutes"], out var minutes) ? minutes : 15;
        _refreshTokenDays = int.TryParse(config["Jwt:RefreshTokenDays"], out var days) ? days : 7;
    }

    /// <summary>
    /// Fail fast: a missing or too-short signing key must stop the service at
    /// startup, not at the first login. Also called from AddIdentityInfrastructure
    /// so the failure happens while Program.cs is still wiring services.
    /// </summary>
    internal static string ValidateSigningKey(string? key)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            throw new InvalidOperationException(
                "Jwt:SigningKey is not configured. Set it from environment/config — never commit a real key.");
        }

        if (key.Length < MinSigningKeyLength)
        {
            throw new InvalidOperationException(
                $"Jwt:SigningKey must be at least {MinSigningKeyLength} characters for HMAC-SHA256.");
        }

        return key;
    }

    public string CreateAccessToken(User user, IReadOnlyList<string> roles, IReadOnlyList<string> permissions,
        IReadOnlyList<Guid>? storeIds = null)
    {
        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, user.Id.ToString()),
            new("tenant_id", user.TenantId.ToString()),
            new(JwtRegisteredClaimNames.Email, user.Email ?? ""),
            new("name", user.FullName ?? ""),
        };
        claims.AddRange(roles.Select(r => new Claim("role", r)));
        claims.AddRange(permissions.Select(p => new Claim("perm", p)));
        if (storeIds is not null)
        {
            claims.AddRange(storeIds.Select(id => new Claim("store_id", id.ToString())));
        }

        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_signingKey));
        var credentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);
        var now = DateTime.UtcNow;

        var token = new JwtSecurityToken(
            issuer: _issuer,
            audience: _audience,
            claims: claims,
            notBefore: now,
            expires: now.AddMinutes(_accessTokenMinutes),
            signingCredentials: credentials);

        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    public string CreateRefreshToken()
    {
        var bytes = RandomNumberGenerator.GetBytes(64);
        return Base64UrlEncoder.Encode(bytes);
    }

    public string HashRefreshToken(string token)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(token));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }
}
