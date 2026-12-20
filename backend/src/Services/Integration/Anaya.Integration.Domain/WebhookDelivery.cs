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
    // Slice 14 S-E15.1: dispatcher lifecycle — RETRYING waits for
    // NextAttemptAt; DEAD_LETTER is the DLQ (replayable, never dropped).
    public const string Retrying = "RETRYING";
    public const string DeadLetter = "DEAD_LETTER";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid WebhookId { get; private set; }
    public string Payload { get; private set; } = "{}";
    public string Status { get; private set; } = Pending;
    public int Attempts { get; private set; }
    public string? LastError { get; private set; }
    public DateTimeOffset? DeliveredAt { get; private set; }
    // Slice 14 dispatcher fields.
    public string? EventType { get; private set; }
    public string? SourceEventId { get; private set; }
    public int PayloadVersion { get; private set; } = 1;
    public DateTimeOffset? NextAttemptAt { get; private set; }
    public int? ResponseStatusCode { get; private set; }
    public string? Signature { get; private set; }
    public DateTimeOffset? DeadLetteredAt { get; private set; }
    public int ReplayCount { get; private set; }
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
        if (Status is not (Pending or Retrying))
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

    /// <summary>Slice 14: delivery created by event routing (S-E15.4).</summary>
    public static Result<WebhookDelivery> CreateRouted(Guid webhookId,
        string eventType, string sourceEventId, string payload, int payloadVersion)
    {
        var created = Create(webhookId, payload);
        if (created.IsFailure) return created;
        var d = created.Value!;
        d.EventType = eventType?.Trim();
        d.SourceEventId = sourceEventId?.Trim();
        d.PayloadVersion = Math.Max(1, payloadVersion);
        d.NextAttemptAt = DateTimeOffset.UtcNow;
        return Result<WebhookDelivery>.Success(d);
    }

    /// <summary>Exponential backoff: 30s, 60s, 120s … capped at 1h.</summary>
    public static TimeSpan BackoffFor(int attempt)
        => TimeSpan.FromSeconds(Math.Min(3600, 30 * Math.Pow(2, Math.Max(0, attempt - 1))));

    public bool IsDue(DateTimeOffset now)
        => Status is Pending or Retrying
           && (NextAttemptAt is null || NextAttemptAt <= now);

    /// <summary>Dispatcher success receipt (2xx from the target).</summary>
    public Result MarkDispatched(int statusCode, string? signature)
    {
        if (Status is not (Pending or Retrying))
            return Result.Failure(Errors.Validation(
                "Only a PENDING/RETRYING delivery can be dispatched."));
        Status = Delivered;
        Attempts += 1;
        ResponseStatusCode = statusCode;
        Signature = signature;
        DeliveredAt = DateTimeOffset.UtcNow;
        NextAttemptAt = null;
        LastError = null;
        return Result.Success();
    }

    /// <summary>Dispatcher failure: retry with backoff inside the budget,
    /// else DEAD_LETTER (DLQ) with the receipt trail kept on attempts.</summary>
    public Result RecordDispatchFailure(string error, int? statusCode,
        string? signature, int maxAttempts, DateTimeOffset now)
    {
        if (Status is not (Pending or Retrying))
            return Result.Failure(Errors.Validation(
                "Only a PENDING/RETRYING delivery can record a dispatch failure."));
        Attempts += 1;
        ResponseStatusCode = statusCode;
        Signature = signature;
        LastError = string.IsNullOrWhiteSpace(error) ? "Dispatch failed." : error.Trim();
        if (Attempts >= Math.Max(1, maxAttempts))
        {
            Status = DeadLetter;
            DeadLetteredAt = now;
            NextAttemptAt = null;
        }
        else
        {
            Status = Retrying;
            NextAttemptAt = now + BackoffFor(Attempts);
        }
        return Result.Success();
    }

    /// <summary>Operator replay from the DLQ / failed queue (S-E15.5):
    /// back to PENDING due now; attempt history stays on receipt rows.</summary>
    public Result Replay()
    {
        if (Status is not (DeadLetter or Failed))
            return Result.Failure(Errors.Validation(
                "Only a DEAD_LETTER or FAILED delivery can be replayed."));
        Status = Pending;
        Attempts = 0;
        ReplayCount += 1;
        DeadLetteredAt = null;
        NextAttemptAt = DateTimeOffset.UtcNow;
        return Result.Success();
    }
}
