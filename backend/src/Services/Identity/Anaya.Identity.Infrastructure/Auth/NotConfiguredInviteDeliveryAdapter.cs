using Anaya.Identity.Application.Services;
using Microsoft.Extensions.Configuration;

namespace Anaya.Identity.Infrastructure.Auth;

/// <summary>
/// Invite delivery placeholder (2027-01-02 GTM slice). No email provider and
/// no Keycloak-admin provisioning are frozen, so this adapter honestly
/// answers NOT_CONFIGURED and sends nothing; the admin shares the one-time
/// token manually. Config keys reserved for the future vendor adapter
/// (values alone do NOT enable sending — a real adapter must be built and
/// registered once a provider is frozen):
///   Invite:Provider, Invite:FromAddress,
///   Invite:KeycloakAdminBaseUrl, Invite:KeycloakRealm,
///   Invite:KeycloakClientId, Invite:KeycloakClientSecret (vault/env only).
/// </summary>
public sealed class NotConfiguredInviteDeliveryAdapter(IConfiguration config)
    : IInviteDeliveryAdapter
{
    public InviteDeliveryResult Status => new(
        InviteDeliveryResult.NotConfigured,
        string.IsNullOrWhiteSpace(config["Invite:Provider"])
            ? "No invite email/Keycloak-admin provider is frozen (Invite:Provider unset). Share the one-time token manually."
            : "Invite:Provider is set but no vendor adapter is built yet. Share the one-time token manually.");

    public Task<InviteDeliveryResult> DeliverAsync(
        Guid tenantId, string email, string rawToken, DateTimeOffset expiresAt,
        CancellationToken ct = default) =>
        Task.FromResult(Status);
}
