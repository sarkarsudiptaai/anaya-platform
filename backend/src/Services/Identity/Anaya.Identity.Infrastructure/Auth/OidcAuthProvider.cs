using System.IdentityModel.Tokens.Jwt;
using System.Text.Json;
using Anaya.Identity.Application.Services;
using Anaya.Shared.Kernel;
using Microsoft.Extensions.Configuration;
using Microsoft.IdentityModel.Tokens;

namespace Anaya.Identity.Infrastructure.Auth;

/// <summary>
/// Generic OpenID Connect provider (blueprint section 7). Reads the provider's
/// discovery document, exchanges authorization codes at the token endpoint, and
/// validates ID-token signatures against the provider JWKS (issuer, audience,
/// expiry). Plain <see cref="HttpClient"/> + <c>System.IdentityModel.Tokens.Jwt</c>
/// only — no extra NuGet package. Config: <c>OAuth:Provider</c> (a name),
/// <c>OAuth:Authority</c>, <c>OAuth:ClientId</c>, <c>OAuth:ClientSecret</c>
/// (environment/config only, never committed).
///
/// A missing or unreachable provider configuration is a server misconfiguration
/// and throws <see cref="InvalidOperationException"/> (HTTP 500 via the global
/// handler). A bad code or an invalid token returns Unauthorized — the caller
/// cannot tell a bad code from an unknown identity. Codes, secrets and tokens
/// are never logged.
/// </summary>
public sealed class OidcAuthProvider : IExternalAuthProvider
{
    private static readonly TimeSpan DiscoveryCacheLifetime = TimeSpan.FromHours(1);
    private static readonly TimeSpan ClockSkew = TimeSpan.FromSeconds(30);

    private readonly HttpClient _http;
    private readonly string _provider;
    private readonly string _authority;
    private readonly string _clientId;
    private readonly string _clientSecret;

    private Discovery? _discovery;
    private DateTimeOffset _discoveryFetchedAt;
    private readonly SemaphoreSlim _discoveryLock = new(1, 1);

    private sealed record Discovery(string Issuer, string TokenEndpoint, string JwksUri);

    public OidcAuthProvider(HttpClient http, IConfiguration config)
    {
        _http = http;
        _provider = config["OAuth:Provider"] ?? "";
        _authority = (config["OAuth:Authority"] ?? "").TrimEnd('/');
        _clientId = config["OAuth:ClientId"] ?? "";
        _clientSecret = config["OAuth:ClientSecret"] ?? "";
    }

    public async Task<Result<ExternalIdentity>> ExchangeCodeAsync(string code, string redirectUri,
        CancellationToken ct = default)
    {
        RequireConfigured(needsSecret: true);
        var discovery = await GetDiscoveryAsync(ct);

        using var content = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code",
            ["code"] = code,
            ["redirect_uri"] = redirectUri,
            ["client_id"] = _clientId,
            ["client_secret"] = _clientSecret,
        });

        using var response = await _http.PostAsync(discovery.TokenEndpoint, content, ct);
        if (!response.IsSuccessStatusCode)
        {
            return Result<ExternalIdentity>.Failure(Errors.Unauthorized("Invalid identity."));
        }

        string idToken;
        try
        {
            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            if (!doc.RootElement.TryGetProperty("id_token", out var idTokenElement)
                || idTokenElement.ValueKind != JsonValueKind.String
                || string.IsNullOrWhiteSpace(idTokenElement.GetString()))
            {
                return Result<ExternalIdentity>.Failure(Errors.Unauthorized("Invalid identity."));
            }

            idToken = idTokenElement.GetString()!;
        }
        catch (JsonException)
        {
            return Result<ExternalIdentity>.Failure(Errors.Unauthorized("Invalid identity."));
        }

        return await ValidateIdTokenInternalAsync(idToken, discovery, ct);
    }

    public async Task<Result<ExternalIdentity>> ValidateIdTokenAsync(string idToken,
        CancellationToken ct = default)
    {
        RequireConfigured(needsSecret: false);
        var discovery = await GetDiscoveryAsync(ct);
        return await ValidateIdTokenInternalAsync(idToken, discovery, ct);
    }

    private async Task<Result<ExternalIdentity>> ValidateIdTokenInternalAsync(string idToken,
        Discovery discovery, CancellationToken ct)
    {
        var signingKeys = await GetSigningKeysAsync(discovery, ct);

        var handler = new JwtSecurityTokenHandler();
        try
        {
            handler.ValidateToken(idToken, new TokenValidationParameters
            {
                ValidateIssuerSigningKey = true,
                IssuerSigningKeys = signingKeys,
                ValidateIssuer = true,
                ValidIssuer = discovery.Issuer,
                ValidateAudience = true,
                ValidAudience = _clientId,
                ValidateLifetime = true,
                ClockSkew = ClockSkew,
            }, out var validatedToken);
            // Read claims off the parsed token, not the ClaimsPrincipal: the
            // handler's inbound claim mapping renames short claims (e.g. "sub"),
            // while JwtSecurityToken carries the raw payload claims.
            var jwt = (JwtSecurityToken)validatedToken;
            var subject = jwt.Subject;
            var email = jwt.Claims.FirstOrDefault(c => c.Type == JwtRegisteredClaimNames.Email)?.Value;
            var fullName = jwt.Claims.FirstOrDefault(c => c.Type == "name")?.Value;
            if (string.IsNullOrWhiteSpace(subject) || string.IsNullOrWhiteSpace(email))
            {
                return Result<ExternalIdentity>.Failure(Errors.Unauthorized("Invalid identity."));
            }

            return Result<ExternalIdentity>.Success(
                new ExternalIdentity(_provider, subject, email, fullName));
        }
        catch (SecurityTokenException)
        {
            return Result<ExternalIdentity>.Failure(Errors.Unauthorized("Invalid identity."));
        }
        catch (ArgumentException)
        {
            return Result<ExternalIdentity>.Failure(Errors.Unauthorized("Invalid identity."));
        }
    }

    private void RequireConfigured(bool needsSecret)
    {
        if (string.IsNullOrWhiteSpace(_provider) || string.IsNullOrWhiteSpace(_authority)
            || string.IsNullOrWhiteSpace(_clientId)
            || (needsSecret && string.IsNullOrWhiteSpace(_clientSecret)))
        {
            throw new InvalidOperationException(
                "OAuth is not configured. Set OAuth:Provider, OAuth:Authority, OAuth:ClientId " +
                "and OAuth:ClientSecret from environment/config — ClientSecret must never be committed.");
        }
    }

    private async Task<Discovery> GetDiscoveryAsync(CancellationToken ct)
    {
        if (_discovery is not null && DateTimeOffset.UtcNow - _discoveryFetchedAt < DiscoveryCacheLifetime)
        {
            return _discovery;
        }

        await _discoveryLock.WaitAsync(ct);
        try
        {
            if (_discovery is not null && DateTimeOffset.UtcNow - _discoveryFetchedAt < DiscoveryCacheLifetime)
            {
                return _discovery;
            }

            using var response = await _http.GetAsync(
                _authority + "/.well-known/openid-configuration", ct);
            if (!response.IsSuccessStatusCode)
            {
                throw new InvalidOperationException(
                    "OAuth provider discovery failed — check OAuth:Authority.");
            }

            var json = await response.Content.ReadAsStringAsync(ct);
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            var issuer = GetRequiredString(root, "issuer");
            var tokenEndpoint = GetRequiredString(root, "token_endpoint");
            var jwksUri = GetRequiredString(root, "jwks_uri");
            if (issuer is null || tokenEndpoint is null || jwksUri is null)
            {
                throw new InvalidOperationException(
                    "OAuth provider discovery document is missing issuer, token_endpoint or jwks_uri.");
            }

            _discovery = new Discovery(issuer, tokenEndpoint, jwksUri);
            _discoveryFetchedAt = DateTimeOffset.UtcNow;
            return _discovery;
        }
        catch (HttpRequestException ex)
        {
            throw new InvalidOperationException(
                "OAuth provider discovery failed — check OAuth:Authority.", ex);
        }
        catch (JsonException ex)
        {
            throw new InvalidOperationException(
                "OAuth provider discovery document is not valid JSON.", ex);
        }
        finally
        {
            _discoveryLock.Release();
        }
    }

    private async Task<IEnumerable<SecurityKey>> GetSigningKeysAsync(Discovery discovery,
        CancellationToken ct)
    {
        try
        {
            using var response = await _http.GetAsync(discovery.JwksUri, ct);
            if (!response.IsSuccessStatusCode)
            {
                throw new InvalidOperationException(
                    "OAuth provider JWKS fetch failed — check the provider discovery document.");
            }

            var json = await response.Content.ReadAsStringAsync(ct);
            return new JsonWebKeySet(json).GetSigningKeys();
        }
        catch (HttpRequestException ex)
        {
            throw new InvalidOperationException("OAuth provider JWKS fetch failed.", ex);
        }
        catch (JsonException ex)
        {
            throw new InvalidOperationException("OAuth provider JWKS is not valid JSON.", ex);
        }
    }

    private static string? GetRequiredString(JsonElement root, string property) =>
        root.TryGetProperty(property, out var element)
        && element.ValueKind == JsonValueKind.String
        && !string.IsNullOrWhiteSpace(element.GetString())
            ? element.GetString()
            : null;
}
