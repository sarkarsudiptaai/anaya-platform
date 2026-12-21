using Anaya.Shared.Kernel;

namespace Anaya.Customer.Domain;

/// <summary>
/// Storefront phone-OTP challenge (C6 gaps G3/G4). The 6-digit code is
/// NEVER stored or logged — only a salted hash (see StorefrontOtpCrypto in
/// Application). One live challenge per (tenant, phone): issuing a new one
/// supersedes the old. Attempts are capped; expiry is 5 minutes.
/// </summary>
public sealed class StorefrontOtpChallenge : IAuditable
{
    public const int MaxAttempts = 5;
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(5);

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    /// <summary>Normalised mobile (phone-first identity key, D-3).</summary>
    public string Phone { get; private set; } = string.Empty;
    public string CodeHash { get; private set; } = string.Empty;
    public string Salt { get; private set; } = string.Empty;
    public int Attempts { get; private set; }
    public DateTimeOffset ExpiresAt { get; private set; }
    public DateTimeOffset? ConsumedAt { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    private StorefrontOtpChallenge()
    {
    }

    public static StorefrontOtpChallenge Create(
        string phone, string codeHash, string salt, DateTimeOffset now) =>
        new()
        {
            Id = Guid.NewGuid(),
            Phone = phone,
            CodeHash = codeHash,
            Salt = salt,
            Attempts = 0,
            ExpiresAt = now.Add(Lifetime),
        };

    public bool IsLive(DateTimeOffset now) =>
        ConsumedAt is null && ExpiresAt > now && Attempts < MaxAttempts;

    /// <summary>Records a wrong-code attempt; returns true when now locked.</summary>
    public bool RegisterFailedAttempt(DateTimeOffset now)
    {
        Attempts++;
        if (Attempts >= MaxAttempts)
        {
            ConsumedAt = now;
            return true;
        }

        return false;
    }

    public void Consume(DateTimeOffset now) => ConsumedAt = now;
}

/// <summary>
/// Storefront refresh session (C6/G4). The refresh token is opaque; only
/// its SHA-256 hash is stored. Rotation: every refresh revokes the
/// presented session and issues a new one in the same family. Presenting
/// an already-revoked token is treated as reuse/theft and revokes the
/// whole family. Lifetime 30 days.
/// </summary>
public sealed class StorefrontRefreshSession : IAuditable
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(30);

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid CustomerId { get; private set; }
    public Guid FamilyId { get; private set; }
    public string TokenHash { get; private set; } = string.Empty;
    public DateTimeOffset ExpiresAt { get; private set; }
    public DateTimeOffset? RevokedAt { get; private set; }
    public Guid? ReplacedBySessionId { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    private StorefrontRefreshSession()
    {
    }

    public static StorefrontRefreshSession Create(
        Guid customerId, Guid familyId, string tokenHash, DateTimeOffset now) =>
        new()
        {
            Id = Guid.NewGuid(),
            CustomerId = customerId,
            FamilyId = familyId,
            TokenHash = tokenHash,
            ExpiresAt = now.Add(Lifetime),
        };

    public bool IsLive(DateTimeOffset now) => RevokedAt is null && ExpiresAt > now;

    public void Revoke(DateTimeOffset now, Guid? replacedBySessionId = null)
    {
        RevokedAt ??= now;
        ReplacedBySessionId ??= replacedBySessionId;
    }
}
