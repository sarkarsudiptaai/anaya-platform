using Anaya.Integration.Domain;

namespace Anaya.Integration.Application;

public sealed record CreateWebhookRequest(Guid ExternalSystemId,
    string EventType, string TargetUrl);

public sealed record UpdateWebhookRequest(string EventType, string TargetUrl);

public sealed record WebhookResponse(Guid Id, Guid ExternalSystemId,
    string EventType, string TargetUrl, string Status,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, int Version)
{
    public static WebhookResponse From(Webhook w) => new(w.Id, w.ExternalSystemId,
        w.EventType, w.TargetUrl, w.Status, w.CreatedAt, w.UpdatedAt, w.Version);
}
