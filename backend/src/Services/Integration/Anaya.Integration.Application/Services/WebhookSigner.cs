using System.Security.Cryptography;
using System.Text;

namespace Anaya.Integration.Application.Services;

/// <summary>
/// Slice 14 (S-E15.1): HMAC-SHA256 webhook signing. Header value format
/// "t=&lt;unix-seconds&gt;,v1=&lt;hex&gt;" over "&lt;t&gt;.&lt;payload&gt;" —
/// receivers recompute and compare in constant time, and reject stale
/// timestamps (replay window). The secret itself is never stored in this
/// service: config holds a secret REFERENCE, resolved by
/// IWebhookSecretResolver at dispatch time.
/// </summary>
public static class WebhookSigner
{
    public const string HeaderName = "X-Anaya-Signature";
    public const string EventHeaderName = "X-Anaya-Event";
    public const string DeliveryHeaderName = "X-Anaya-Delivery";

    public static string Sign(string secret, long unixSeconds, string payload)
    {
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(secret));
        var hash = hmac.ComputeHash(
            Encoding.UTF8.GetBytes($"{unixSeconds}.{payload}"));
        return $"t={unixSeconds},v1={Convert.ToHexString(hash).ToLowerInvariant()}";
    }

    public static bool Verify(string secret, string header, string payload,
        long nowUnixSeconds, long toleranceSeconds = 300)
    {
        var parts = (header ?? string.Empty).Split(',')
            .Select(p => p.Split('=', 2))
            .Where(p => p.Length == 2)
            .ToDictionary(p => p[0].Trim(), p => p[1].Trim());
        if (!parts.TryGetValue("t", out var tRaw)
            || !long.TryParse(tRaw, out var t)
            || !parts.TryGetValue("v1", out var given))
            return false;
        if (Math.Abs(nowUnixSeconds - t) > toleranceSeconds) return false;
        var expected = Sign(secret, t, payload).Split("v1=")[1];
        return CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(expected), Encoding.UTF8.GetBytes(given));
    }
}

/// <summary>Resolves a secret reference (config value) to the secret.
/// Default implementation reads Integration:WebhookSigningSecret from
/// environment/config; a vault-backed resolver replaces it later.</summary>
public interface IWebhookSecretResolver
{
    string? Resolve(string? secretReference);
}

/// <summary>Transport seam: the real HTTP sender is config-gated
/// (Integration:Dispatcher:Enabled); disabled = NOT_CONFIGURED receipt,
/// nothing sent. Tests use a fake transport.</summary>
public interface IWebhookTransport
{
    Task<WebhookTransportResult> SendAsync(string targetUrl, string payload,
        IReadOnlyDictionary<string, string> headers, CancellationToken ct = default);
}

public sealed record WebhookTransportResult(string Outcome, int? StatusCode,
    string? Error)
{
    public const string Delivered = "DELIVERED";
    public const string Failed = "FAILED";
    public const string NotConfigured = "NOT_CONFIGURED";
}
