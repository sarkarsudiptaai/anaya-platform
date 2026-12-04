using Anaya.Shared.Kernel;

namespace Anaya.Integration.Domain;

/// <summary>
/// One recorded delivery attempt for a webhook. The outcome is RECORDED
/// here, as reported by whatever runs the dispatch — this service does
/// not dispatch. Lifecycle: PENDING → DELIVERED (DeliveredAt stamped) or
/// PENDING → FAILED (LastError recorded). Both transitions are terminal:
/// a retry is a NEW delivery row, never a re-send of this one. Attempts
/// counts the dispatch attempts recorded against this row — one, in
/// practice, since the row is terminal after its first outcome — and is
/// incremented by the transition that records the outcome. The payload is
/// the caller's JSON document; the Domain never parses JSON.
/// </summary>
public sealed class WebhookDelivery : IAuditable
{
    public const string Pending = "PENDING";
    public const string Delivered = "DELIVERED";
    public const string Failed = "FAILED";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid WebhookId { get; private set; }
    public string Payload { get; private set; } = "{}";
    public string Status { get; private set; } = Pending;
    public int Attempts { get; private set; }
    public string? LastError { get; private set; }
    public DateTimeOffset? DeliveredAt { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // EF Core.
    private WebhookDelivery()
    {
    }

    private WebhookDelivery(Guid webhookId, string payload)
    {
        Id = Guid.NewGuid();
        WebhookId = webhookId;
        Payload = payload;
    }

    public static Result<WebhookDelivery> Create(Guid webhookId, string? payload)
    {
        if (webhookId == Guid.Empty)
        {
            return Result<WebhookDelivery>.Failure(Errors.Validation(
                "WebhookId is required."));
        }

        var resolvedPayload = string.IsNullOrWhiteSpace(payload) ? "{}" : payload;
        return Result<WebhookDelivery>.Success(new WebhookDelivery(
            webhookId, resolvedPayload));
    }

    public Result MarkDelivered()
    {
        if (Status != Pending)
        {
            return Result.Failure(Errors.Validation(
                "Only a PENDING delivery can be marked delivered."));
        }

        Status = Delivered;
        Attempts += 1;
        DeliveredAt = DateTimeOffset.UtcNow;
        return Result.Success();
    }

    public Result MarkFailed(string? lastError)
    {
        if (Status != Pending)
        {
            return Result.Failure(Errors.Validation(
                "Only a PENDING delivery can be marked failed."));
        }

        Status = Failed;
        Attempts += 1;
        LastError = string.IsNullOrWhiteSpace(lastError) ? null : lastError.Trim();
        return Result.Success();
    }
}
