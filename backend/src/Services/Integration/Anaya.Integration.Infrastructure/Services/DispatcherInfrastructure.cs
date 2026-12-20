using System.Text;
using Anaya.Integration.Application.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Anaya.Integration.Infrastructure.Services;

/// <summary>
/// Slice 14 (S-E15.1): real HTTP webhook transport, CONFIG-GATED. Sends
/// only when Integration:Dispatcher:Enabled=true (operator decision after
/// configuring systems + signing secret); otherwise answers
/// NOT_CONFIGURED and opens no connection — the placeholder rule holds
/// by default. This is Anaya's own signed webhook to an operator-
/// configured URL, not a vendor adapter call.
/// </summary>
public sealed class HttpWebhookTransport : IWebhookTransport
{
    private readonly IHttpClientFactory _clients;
    private readonly IConfiguration _config;
    private readonly ILogger<HttpWebhookTransport> _logger;

    public HttpWebhookTransport(IHttpClientFactory clients,
        IConfiguration config, ILogger<HttpWebhookTransport> logger)
    {
        _clients = clients; _config = config; _logger = logger;
    }

    public bool Enabled => string.Equals(
        _config["Integration:Dispatcher:Enabled"], "true",
        StringComparison.OrdinalIgnoreCase);

    public async Task<WebhookTransportResult> SendAsync(string targetUrl,
        string payload, IReadOnlyDictionary<string, string> headers,
        CancellationToken ct = default)
    {
        if (!Enabled)
            return new WebhookTransportResult(
                WebhookTransportResult.NotConfigured, null,
                "Dispatcher disabled (Integration:Dispatcher:Enabled is not " +
                "true): nothing sent. Configure the external system, signing " +
                "secret reference and enable the dispatcher to send.");
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, targetUrl)
            {
                Content = new StringContent(payload, Encoding.UTF8,
                    "application/json"),
            };
            foreach (var (key, value) in headers)
            {
                if (!string.Equals(key, "Content-Type",
                        StringComparison.OrdinalIgnoreCase))
                    request.Headers.TryAddWithoutValidation(key, value);
            }
            var client = _clients.CreateClient("anaya-webhooks");
            client.Timeout = TimeSpan.FromSeconds(15);
            using var response = await client.SendAsync(request, ct);
            var code = (int)response.StatusCode;
            return response.IsSuccessStatusCode
                ? new WebhookTransportResult(
                    WebhookTransportResult.Delivered, code, null)
                : new WebhookTransportResult(WebhookTransportResult.Failed,
                    code, $"Target answered HTTP {code}.");
        }
        catch (Exception ex) when (ex is HttpRequestException
            or TaskCanceledException)
        {
            _logger.LogWarning(ex, "Webhook dispatch to {Target} failed.", targetUrl);
            return new WebhookTransportResult(WebhookTransportResult.Failed,
                null, ex.Message);
        }
    }
}

/// <summary>Secret references resolve from environment/config only —
/// raw secrets are never stored in integration_configs (reference only).
/// A vault-backed resolver can replace this behind the same interface.</summary>
public sealed class ConfigWebhookSecretResolver : IWebhookSecretResolver
{
    private readonly IConfiguration _config;
    public ConfigWebhookSecretResolver(IConfiguration config) => _config = config;

    public string? Resolve(string? secretReference)
    {
        var direct = _config["Integration:WebhookSigningSecret"];
        if (!string.IsNullOrWhiteSpace(direct)) return direct;
        if (string.IsNullOrWhiteSpace(secretReference)) return null;
        // Reference shape "env:NAME" reads that environment variable.
        if (secretReference.StartsWith("env:", StringComparison.OrdinalIgnoreCase))
            return Environment.GetEnvironmentVariable(secretReference[4..]);
        return null;
    }
}
