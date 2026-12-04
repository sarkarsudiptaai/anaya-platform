using Anaya.Shared.Kernel;

namespace Anaya.Identity.Domain;

/// <summary>
/// Opaque refresh tokens. Only the SHA-256 hash of the token is stored; the raw
/// token is shown to the caller once, at issue time. Rotation marks the old row
/// revoked and points it at the new row (ReplacedByTokenId); presenting an
/// already-rotated token means possible theft and revokes every token for that user.
/// </summary>
public sealed class RefreshToken : IHasTenant, IHasCreatedAt
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid UserId { get; private set; }
    public string TokenHash { get; private set; } = string.Empty;
    public DateTimeOffset ExpiresAt { get; private set; }
    public DateTimeOffset? RevokedAt { get; private set; }
    public Guid? ReplacedByTokenId { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }

    // EF Core.
    private RefreshToken()
    {
    }

    private RefreshToken(Guid tenantId, Guid userId, string tokenHash, DateTimeOffset expiresAt)
    {
        Id = Guid.NewGuid();
        TenantId = tenantId;
        UserId = userId;
        TokenHash = tokenHash;
        ExpiresAt = expiresAt;
    }

    public static Result<RefreshToken> Create(Guid tenantId, Guid userId, string tokenHash, DateTimeOffset expiresAt)
    {
        if (tenantId == Guid.Empty)
        {
            return Result<RefreshToken>.Failure(Errors.Validation("TenantId is required."));
        }

        if (userId == Guid.Empty)
        {
            return Result<RefreshToken>.Failure(Errors.Validation("UserId is required."));
        }

        if (string.IsNullOrWhiteSpace(tokenHash))
        {
            return Result<RefreshToken>.Failure(Errors.Validation("TokenHash is required."));
        }

        return Result<RefreshToken>.Success(new RefreshToken(tenantId, userId, tokenHash, expiresAt));
    }

    public bool IsRevoked => RevokedAt is not null;

    public bool IsExpired(DateTimeOffset now) => now >= ExpiresAt;

    public Result Revoke(DateTimeOffset revokedAt, Guid? replacedByTokenId = null)
    {
        if (RevokedAt is not null)
        {
            return Result.Failure(Errors.Validation("Refresh token is already revoked."));
        }

        RevokedAt = revokedAt;
        ReplacedByTokenId = replacedByTokenId;
        return Result.Success();
    }
}
