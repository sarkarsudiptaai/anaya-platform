using Anaya.Shared.Kernel;

namespace Anaya.Identity.Application.Services;

/// <summary>
/// An external identity as proved by an OAuth 2.0 / OpenID Connect provider.
/// The provider's subject is the stable key; the email is how the identity is
/// matched to a local user on first login (JIT linking). FullName is optional —
/// not every provider puts a name in the ID token.
/// </summary>
public sealed record ExternalIdentity(string Provider, string Subject, string Email, string? FullName);

/// <summary>
/// The provider boundary for authentication (blueprint section 7). This
/// platform stores no passwords: the external provider proves who the user is,
/// and this service only decides what that user may do (roles/permissions)
/// and mints the platform JWT that carries those permissions.
/// Swapping providers = a new implementation of this interface + config;
/// nothing else changes.
/// </summary>
public interface IExternalAuthProvider
{
    /// <summary>
    /// Exchanges an authorization code for the provider's ID token and returns
    /// the identity it proves. Failures return Unauthorized — the caller cannot
    /// tell a bad code from an unknown identity.
    /// </summary>
    Task<Result<ExternalIdentity>> ExchangeCodeAsync(string code, string redirectUri,
        CancellationToken ct = default);

    /// <summary>
    /// Validates a provider ID token directly (signature, issuer, audience,
    /// expiry) and returns the identity it proves.
    /// </summary>
    Task<Result<ExternalIdentity>> ValidateIdTokenAsync(string idToken,
        CancellationToken ct = default);
}
