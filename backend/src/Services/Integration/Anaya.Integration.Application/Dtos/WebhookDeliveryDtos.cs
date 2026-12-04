using Anaya.Integration.Domain;

namespace Anaya.Integration.Application;

public sealed record RecordWebhookDeliveryRequest(Guid WebhookId, string? Payload);

public sealed record MarkWebhookDeliveryFailedRequest(string? LastError);

public sealed record WebhookDeliveryResponse(Guid Id, Guid WebhookId,
    string Payload, string Status, int Attempts, string? LastError,
    DateTimeOffset? DeliveredAt,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, int Version)
{
    public static WebhookDeliveryResponse From(WebhookDelivery d) => new(d.Id,
        d.WebhookId, d.Payload, d.Status, d.Attempts, d.LastError,
        d.DeliveredAt, d.CreatedAt, d.UpdatedAt, d.Version);
}
