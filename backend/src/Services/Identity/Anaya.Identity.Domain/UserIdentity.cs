using Anaya.Shared.Kernel;

namespace Anaya.Identity.Domain;

/// <summary>
/// Which external OAuth identity belongs to which local user. The provider's
/// subject is the stable key (emails can change at the provider). A user may
/// link more than one provider over time. UNIQUE (provider, subject) and
/// UNIQUE (user_id, provider). No password of any kind is stored here — or
/// anywhere on this platform; authentication is delegated to the provider.
/// </summary>
public sealed class UserIdentity : IHasTenant, IHasCreatedAt
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid UserId { get; private set; }
    public string Provider { get; private set; } = string.Empty;
    public string Subject { get; private set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; set; }

    // EF Core.
    private UserIdentity()
    {
    }

    private UserIdentity(Guid tenantId, Guid userId, string provider, string subject)
    {
        Id = Guid.NewGuid();
        TenantId = tenantId;
        UserId = userId;
        Provider = provider;
        Subject = subject;
    }

    public static Result<UserIdentity> Create(Guid tenantId, Guid userId, string provider, string subject)
    {
        if (tenantId == Guid.Empty)
        {
            return Result<UserIdentity>.Failure(Errors.Validation("TenantId is required."));
        }

        if (userId == Guid.Empty)
        {
            return Result<UserIdentity>.Failure(Errors.Validation("UserId is required."));
        }

        if (string.IsNullOrWhiteSpace(provider))
        {
            return Result<UserIdentity>.Failure(Errors.Validation("Provider is required."));
        }

        if (string.IsNullOrWhiteSpace(subject))
        {
            return Result<UserIdentity>.Failure(Errors.Validation("Subject is required."));
        }

        return Result<UserIdentity>.Success(new UserIdentity(tenantId, userId, provider.Trim(), subject.Trim()));
    }
}
