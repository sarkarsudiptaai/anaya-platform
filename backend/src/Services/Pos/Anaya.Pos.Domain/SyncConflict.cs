using Anaya.Shared.Kernel;

namespace Anaya.Pos.Domain;

/// <summary>
/// Where local and server copies disagree, a person decides — the conflict
/// stays OPEN until resolved. Server wins for masters; the charged price on
/// a bill never changes. Slice 5 (S-E4.3): ingestion conflicts are typed
/// (ConflictType) and resolution EXECUTES an action — accept the charged
/// price, accept a late business date, repost to an open session, or
/// reverse the sale (void + PosSaleVoided) — it is not free text that
/// changes nothing. ExecutedAction/ExecutedAt record what the system
/// actually did. Payloads are JSON text, stored as strings like the
/// kernel's OutboxEvent, so the Domain stays free of JSON types.
/// </summary>
public sealed class SyncConflict : IAuditable
{
    public const string Open = "OPEN";
    public const string Resolved = "RESOLVED";

    // Ingestion conflict types (S-E4.3). MANUAL = raised through the old
    // manual API without a type.
    public const string Manual = "MANUAL";
    public const string PriceVariance = "PRICE_VARIANCE";
    public const string TaxVariance = "TAX_VARIANCE";
    public const string BlockedSkuSold = "BLOCKED_SKU_SOLD";
    public const string UnlistedSkuSold = "UNLISTED_SKU_SOLD";
    public const string UnknownSkuSold = "UNKNOWN_SKU_SOLD";
    public const string OversellRisk = "OVERSELL_RISK";
    public const string LateClosedDay = "LATE_CLOSED_DAY";
    public const string ClockSkew = "CLOCK_SKEW";
    public const string SequenceGap = "SEQUENCE_GAP";
    public const string DuplicateMismatch = "DUPLICATE_MISMATCH";
    // Slice 10 Part B: offline customer tenders captured against the
    // device pack (stale balance) — accepted with the sale, never
    // silently double-spent; a manager reconciles against Customer.
    public const string LoyaltyRedeemOffline = "LOYALTY_REDEEM_OFFLINE";
    public const string CouponOffline = "COUPON_OFFLINE";
    public const string CreditOffline = "CREDIT_OFFLINE";
    public const string CustomerUnknownOffline = "CUSTOMER_UNKNOWN_OFFLINE";

    // Executed resolution actions (S-E4.3).
    public const string AcceptChargedPrice = "ACCEPT_CHARGED_PRICE";
    public const string AcceptAsLate = "ACCEPT_AS_LATE";
    public const string RepostToSession = "REPOST_TO_SESSION";
    public const string ReverseSale = "REVERSE_SALE";
    public const string Acknowledge = "ACKNOWLEDGE";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public string DocumentType { get; private set; } = string.Empty;
    public Guid DocumentId { get; private set; }
    public string? LocalPayload { get; private set; }
    public string? ServerPayload { get; private set; }
    public string Status { get; private set; } = Open;
    public Guid? ResolvedBy { get; private set; }
    public string? Resolution { get; private set; }
    public string ConflictType { get; private set; } = Manual;
    public Guid? DeviceId { get; private set; }
    public Guid? IngestionId { get; private set; }
    public string? Detail { get; private set; }
    public string? ExecutedAction { get; private set; }
    public DateTimeOffset? ExecutedAt { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // EF Core.
    private SyncConflict()
    {
    }

    private SyncConflict(string documentType, Guid documentId, string? localPayload,
        string? serverPayload)
    {
        Id = Guid.NewGuid();
        DocumentType = documentType;
        DocumentId = documentId;
        LocalPayload = localPayload;
        ServerPayload = serverPayload;
    }

    public static Result<SyncConflict> Create(string documentType, Guid documentId,
        string? localPayload, string? serverPayload,
        string? conflictType = null, Guid? deviceId = null,
        Guid? ingestionId = null, string? detail = null)
    {
        if (string.IsNullOrWhiteSpace(documentType))
        {
            return Result<SyncConflict>.Failure(Errors.Validation(
                "DocumentType is required."));
        }

        if (documentId == Guid.Empty)
        {
            return Result<SyncConflict>.Failure(Errors.Validation(
                "DocumentId is required."));
        }

        var created = new SyncConflict(documentType.Trim(), documentId,
            string.IsNullOrWhiteSpace(localPayload) ? null : localPayload,
            string.IsNullOrWhiteSpace(serverPayload) ? null : serverPayload)
        {
            ConflictType = string.IsNullOrWhiteSpace(conflictType)
                ? Manual : conflictType.Trim().ToUpperInvariant(),
            DeviceId = deviceId,
            IngestionId = ingestionId,
            Detail = string.IsNullOrWhiteSpace(detail) ? null : detail.Trim(),
        };
        return Result<SyncConflict>.Success(created);
    }

    public Result Resolve(Guid resolvedBy, string resolution)
    {
        if (Status != Open)
        {
            return Result.Failure(Errors.Validation(
                $"Only an OPEN conflict can be resolved (current status: {Status})."));
        }

        if (resolvedBy == Guid.Empty)
        {
            return Result.Failure(Errors.Validation("ResolvedBy is required."));
        }

        if (string.IsNullOrWhiteSpace(resolution))
        {
            return Result.Failure(Errors.Validation("Resolution is required."));
        }

        ResolvedBy = resolvedBy;
        Resolution = resolution.Trim();
        Status = Resolved;
        return Result.Success();
    }

    /// <summary>Resolves AND records the action the system executed
    /// (S-E4.3): the handler performs the effect (repost/reverse/accept)
    /// in the same transaction as this state change.</summary>
    public Result ResolveWithExecution(Guid resolvedBy, string resolution,
        string executedAction, DateTimeOffset now)
    {
        var resolved = Resolve(resolvedBy, resolution);
        if (resolved.IsFailure) return resolved;
        ExecutedAction = executedAction.Trim().ToUpperInvariant();
        ExecutedAt = now;
        return Result.Success();
    }
}
