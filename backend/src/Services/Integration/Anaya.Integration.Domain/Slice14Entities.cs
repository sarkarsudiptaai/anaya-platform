using Anaya.Shared.Kernel;

namespace Anaya.Integration.Domain;

/// <summary>
/// Slice 14 (S-E15.1): one dispatcher attempt receipt — append-only proof of
/// what was sent (signature), what came back (status/error) and when. The
/// delivery row carries the current state; receipts carry the trail,
/// including NOT_CONFIGURED attempts (dispatcher disabled / no signing
/// secret resolved — nothing was sent, and the receipt says so).
/// </summary>
public sealed class WebhookDeliveryAttempt : IAuditable
{
    public const string Delivered = "DELIVERED";
    public const string Failed = "FAILED";
    public const string NotConfigured = "NOT_CONFIGURED";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid WebhookDeliveryId { get; private set; }
    public int AttemptNumber { get; private set; }
    public string Outcome { get; private set; } = Failed;
    public int? ResponseStatusCode { get; private set; }
    public string? Error { get; private set; }
    public string? Signature { get; private set; }
    public DateTimeOffset AttemptedAt { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    private WebhookDeliveryAttempt() { }

    public static WebhookDeliveryAttempt Record(Guid deliveryId, int attemptNumber,
        string outcome, int? statusCode, string? error, string? signature,
        DateTimeOffset attemptedAt) => new()
    {
        Id = Guid.NewGuid(),
        WebhookDeliveryId = deliveryId,
        AttemptNumber = attemptNumber,
        Outcome = outcome,
        ResponseStatusCode = statusCode,
        Error = error,
        Signature = signature,
        AttemptedAt = attemptedAt,
    };
}

/// <summary>
/// Slice 14 (S-E15.3): one validated import row staged by the pipeline.
/// Valid rows commit here (status COMMITTED) and an ImportRowsCommitted
/// outbox event tells the owning service to apply them — Integration never
/// writes another service's tables. Invalid rows are kept with their
/// rejection reason so the validation report is durable, not a response
/// the operator can lose.
/// </summary>
public sealed class ImportJobRow : IAuditable
{
    public const string Committed = "COMMITTED";
    public const string Rejected = "REJECTED";
    public const string DryRunValid = "DRY_RUN_VALID";
    public const string Applied = "APPLIED";
    public const string ApplyFailed = "APPLY_FAILED";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid ImportJobId { get; private set; }
    public int RowNumber { get; private set; }
    public string RowJson { get; private set; } = "{}";
    public string Status { get; private set; } = Rejected;
    public string? Error { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    private ImportJobRow() { }

    public static ImportJobRow Create(Guid jobId, int rowNumber, string rowJson,
        string status, string? error) => new()
    {
        Id = Guid.NewGuid(),
        ImportJobId = jobId,
        RowNumber = rowNumber,
        RowJson = string.IsNullOrWhiteSpace(rowJson) ? "{}" : rowJson,
        Status = status,
        Error = error,
    };

    /// <summary>Slice A dry-run → apply transition.</summary>
    public Result MarkCommitted()
    {
        if (Status != DryRunValid)
            return Result.Failure(Errors.Conflict(
                $"Row is {Status}; only DRY_RUN_VALID rows can be applied."));
        Status = Committed;
        Error = null;
        return Result.Success();
    }

    public void MarkApplied() { Status = Applied; Error = null; }
    public void MarkApplyFailed(string error)
    { Status = ApplyFailed; Error = error; }
}
