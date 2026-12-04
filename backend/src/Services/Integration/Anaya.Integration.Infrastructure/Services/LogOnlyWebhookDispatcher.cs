using Anaya.Integration.Application.Services;
using Microsoft.Extensions.Logging;

namespace Anaya.Integration.Infrastructure.Services;

/// <summary>
/// The default webhook dispatcher: log-only. It records the would-be dispatch
/// (webhook, target URL, payload) and reports it as not delivered — external
/// integrations stay placeholders, so no live HTTP call to any external system
/// is made from this service. No handler calls this interface yet, deliberately
/// (Application/Services/IWebhookDispatcher): deliveries are RECORDED through
/// this API by whatever runs the dispatch (a future worker), and the outcome
/// is reported via MarkWebhookDeliveryDelivered / MarkWebhookDeliveryFailed.
/// A vendor adapter replaces this implementation, never the callers.
/// </summary>
public sealed class LogOnlyWebhookDispatcher : IWebhookDispatcher
{
    private readonly ILogger<LogOnlyWebhookDispatcher> _logger;

    public LogOnlyWebhookDispatcher(ILogger<LogOnlyWebhookDispatcher> logger)
    {
        _logger = logger;
    }

    public Task<WebhookDispatchResult> DispatchAsync(Guid webhookId, string targetUrl,
        string payload, CancellationToken ct = default)
    {
        _logger.LogInformation(
            "Webhook dispatch skipped (placeholder mode): webhook {WebhookId}, " +
            "target {TargetUrl}. No live HTTP call was made.",
            webhookId, targetUrl);
        return Task.FromResult(new WebhookDispatchResult(
            Delivered: false,
            StatusCode: 0,
            Error: "Placeholder dispatcher — no live HTTP call is made from this service."));
    }
}
