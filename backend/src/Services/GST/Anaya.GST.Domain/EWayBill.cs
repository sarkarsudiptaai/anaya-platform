using Anaya.Shared.Kernel;

namespace Anaya.GST.Domain;

/// <summary>
/// One e-way bill for goods movement. The document it travels with
/// (DocumentId + DocumentType, e.g. an invoice or a delivery) lives in
/// another service — plain uuids, no FK across services. Generation
/// against the government portal is an external integration: placeholders
/// only, no live portal calls (Babi's standing decision). The e-way bill
/// number, when present, is unique per tenant. Once recorded, an e-way
/// bill is never edited; cancellation and expiry are status transitions,
/// never deletes.
/// </summary>
public sealed class EWayBill : IAuditable
{
    public const string Active = "ACTIVE";
    public const string Expired = "EXPIRED";
    public const string Cancelled = "CANCELLED";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public string DocumentType { get; private set; } = string.Empty;
    public Guid DocumentId { get; private set; }
    public string? EwbNumber { get; private set; }
    public DateTimeOffset? ValidFrom { get; private set; }
    public DateTimeOffset? ValidTo { get; private set; }
    public string Status { get; private set; } = Active;
    // Slice 12 placeholder provider seam: NOT_CONFIGURED until a vendor is
    // frozen; queue/retry/cancel-window fields only, no portal behaviour.
    public const string ProviderNotConfigured = "NOT_CONFIGURED";
    public const string ProviderQueued = "QUEUED";
    public const string ProviderIssued = "ISSUED";
    public const string ProviderFailed = "FAILED";
    public string ProviderStatus { get; private set; } = ProviderNotConfigured;
    public int RetryCount { get; private set; }
    public DateTimeOffset? CancelDeadline { get; private set; }
    public string? PayloadJson { get; private set; }
    public string? ProviderError { get; private set; }
    public void SetProvider(string status, string? payloadJson, string? error,
        DateTimeOffset? cancelDeadline)
    {
        ProviderStatus = status; PayloadJson = payloadJson;
        ProviderError = error; CancelDeadline = cancelDeadline;
    }
    public void RecordRetry() => RetryCount++;

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // EF Core.
    private EWayBill()
    {
    }

    private EWayBill(string documentType, Guid documentId, string? ewbNumber,
        DateTimeOffset? validFrom, DateTimeOffset? validTo)
    {
        Id = Guid.NewGuid();
        DocumentType = documentType;
        DocumentId = documentId;
        EwbNumber = ewbNumber;
        ValidFrom = validFrom;
        ValidTo = validTo;
    }

    public static Result<EWayBill> Create(string documentType, Guid documentId,
        string? ewbNumber, DateTimeOffset? validFrom, DateTimeOffset? validTo)
    {
        if (string.IsNullOrWhiteSpace(documentType))
        {
            return Result<EWayBill>.Failure(Errors.Validation(
                "DocumentType is required."));
        }

        if (documentId == Guid.Empty)
        {
            return Result<EWayBill>.Failure(Errors.Validation("DocumentId is required."));
        }

        if (validFrom.HasValue && validTo.HasValue && validTo < validFrom)
        {
            return Result<EWayBill>.Failure(Errors.Validation(
                "ValidTo must not be before ValidFrom."));
        }

        return Result<EWayBill>.Success(new EWayBill(documentType.Trim(), documentId,
            string.IsNullOrWhiteSpace(ewbNumber) ? null : ewbNumber.Trim(),
            validFrom, validTo));
    }

    /// <summary>Cancels an active e-way bill.</summary>
    public Result Cancel()
    {
        if (Status != Active)
        {
            return Result.Failure(Errors.Validation(
                "Only an ACTIVE e-way bill can be cancelled."));
        }

        Status = Cancelled;
        return Result.Success();
    }

    /// <summary>
    /// Marks an active e-way bill expired. This is a recorded decision by
    /// the operator — the validity window is the operator's data, and no
    /// background expiry worker exists in this layer.
    /// </summary>
    public Result MarkExpired()
    {
        if (Status != Active)
        {
            return Result.Failure(Errors.Validation(
                "Only an ACTIVE e-way bill can be marked expired."));
        }

        Status = Expired;
        return Result.Success();
    }
}
