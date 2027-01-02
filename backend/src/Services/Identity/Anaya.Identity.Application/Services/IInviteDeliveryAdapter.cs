namespace Anaya.Identity.Application.Services;

/// <summary>Honest delivery state for an invite. NOT_CONFIGURED means no
/// email/Keycloak-admin provider is frozen — nothing was sent.</summary>
public sealed record InviteDeliveryResult(string Status, string Detail)
{
    public const string NotConfigured = "NOT_CONFIGURED";
    public const string ManualToken = "MANUAL_TOKEN";
    public const string Sent = "SENT";
}

/// <summary>
/// Invite delivery / identity-provisioning boundary (2027-01-02 GTM slice).
/// A future vendor adapter (transactional email and/or Keycloak Admin API
/// user creation) implements this behind config once Babi freezes a
/// provider. Until then the registered implementation answers NOT_CONFIGURED
/// and the invite token is shared manually — never claim an invite was
/// emailed when it was not. No vendor is invented here.
/// </summary>
public interface IInviteDeliveryAdapter
{
    /// <summary>Config state without side effects, for status endpoints.</summary>
    InviteDeliveryResult Status { get; }

    /// <summary>Attempt delivery of the raw token to the invitee. The raw
    /// token exists only at create time; only its hash is stored.</summary>
    Task<InviteDeliveryResult> DeliverAsync(
        Guid tenantId, string email, string rawToken, DateTimeOffset expiresAt,
        CancellationToken ct = default);
}
