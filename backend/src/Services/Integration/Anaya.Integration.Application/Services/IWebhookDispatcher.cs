namespace Anaya.Integration.Application.Services;

/// <summary>
/// PLACEHOLDER — the swappable seam for outbound webhook dispatch.
/// External integrations stay as placeholders (Babi's decision
/// 2026-12-04): no live vendor call is built now, interfaces + config
/// only, vendors configurable, none invented. The default implementation
/// (Infrastructure) only LOGS the attempt and reports it as not delivered
/// — it never opens an HTTP connection to any external system. A real
/// vendor adapter replaces it later without touching Domain or
/// Application: same interface, new implementation + config.
///
/// No handler calls this interface yet, deliberately: deliveries are
/// RECORDED through this API by whatever runs the dispatch (a future
/// worker), and the outcome is reported via
/// <c>MarkWebhookDeliveryDelivered</c> / <c>MarkWebhookDeliveryFailed</c>.
/// The interface exists now so the dispatcher worker and its log-only
/// default have a contract to build against.
/// </summary>
public interface IWebhookDispatcher
{
    Task<WebhookDispatchResult> DispatchAsync(Guid webhookId, string targetUrl,
        string payload, CancellationToken ct = default);
}

/// <summary>
/// The outcome of one dispatch attempt, as reported by the dispatcher.
/// <c>Delivered</c> is true only when the target answered with a 2xx
/// status; anything else carries the status code and/or the error text.
/// </summary>
public sealed record WebhookDispatchResult(bool Delivered, int StatusCode, string? Error);
