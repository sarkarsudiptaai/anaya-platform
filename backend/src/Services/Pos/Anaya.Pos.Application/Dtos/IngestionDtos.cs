using Anaya.Pos.Domain;

namespace Anaya.Pos.Application;

// ---- Offline ingestion protocol (Slice 5, S-E4.2/S-E4.3) ----
// One document = one atomic ingestion unit (sale + lines + payments).
// The device uploads a batch; the server answers per document:
// ACCEPTED / ACCEPTED_WITH_CONFLICTS / DUPLICATE / REJECTED with reasons.
// A rejected document is never deleted server-side or device-side — it
// stays visible until a person deals with it.

public sealed record IngestLineRequest(Guid SkuId, decimal Qty, decimal UnitPrice,
    decimal Discount, decimal TaxRate, Guid? BatchId = null,
    decimal? StockSnapshotQty = null, bool TaxInclusive = false,
    string? HsnCode = null,
    // Slice 7 handheld scans: owning line (PO/pick), location, carton.
    Guid? ReferenceLineId = null, Guid? LocationId = null,
    string? CartonCode = null);

public sealed record IngestPaymentRequest(string Method, decimal Amount,
    string? Reference = null, string? Status = null,
    DateOnly? DueDate = null);

/// <summary>Bounded-authority override recorded on the device (S-E4.4):
/// who approved selling beyond a limit and why. Claimed on the device,
/// recorded server-side, never trusted for authorization.</summary>
public sealed record OfflineOverrideRequest(string? ApproverName = null,
    Guid? ApproverId = null, string? Reason = null);

public sealed record IngestDocumentRequest(
    string DocumentType,
    Guid ClientDocumentId,
    long DeviceSequence,
    string IdempotencyKey,
    string? InvoiceNumber,
    Guid StoreId,
    Guid TillId,
    Guid? DaySessionId,
    Guid? CustomerId,
    DateTimeOffset ClientCreatedAt,
    long? PackVersionUsed,
    Guid? CashierId,
    decimal GrandTotal,
    IReadOnlyList<IngestLineRequest> Lines,
    IReadOnlyList<IngestPaymentRequest> Payments,
    OfflineOverrideRequest? Override = null,
    string? Reference = null,
    // Slice 10 Part B: phone snapshot of the pack customer attached
    // offline (D-3 identity); null for walk-in.
    string? CustomerPhone = null);

public sealed record IngestBatchRequest(IReadOnlyList<IngestDocumentRequest> Documents);

public sealed record IngestConflictNote(string ConflictType, string Detail);

/// <summary>Per-line revalidation outcome (S-E4.2): masters server-wins,
/// the charged price stands — variance is reported, never repriced.</summary>
public sealed record IngestLineOutcome(Guid SkuId, string PriceOutcome,
    decimal? PackPrice, decimal ChargedPrice, string TaxOutcome,
    decimal? PackTaxRate, decimal ChargedTaxRate, string Sellability);

public sealed record IngestDocumentResult(
    Guid ClientDocumentId,
    long DeviceSequence,
    string Outcome, // ACCEPTED | ACCEPTED_WITH_CONFLICTS | DUPLICATE | REJECTED
    Guid? ServerSaleId,
    string? InvoiceNumber,
    DateOnly? BusinessDate,
    string? ReasonCode,
    string? Reason,
    IReadOnlyList<IngestConflictNote> Conflicts,
    IReadOnlyList<IngestLineOutcome> LineOutcomes);

public sealed record IngestBatchResponse(Guid DeviceId, DateTimeOffset ServerTime,
    long LatestPackVersion, long LastIngestedSequence,
    IReadOnlyList<IngestDocumentResult> Results);

/// <summary>Real queue state from ingestion (S-E4.6): what the server
/// actually holds for this device — rejected documents and open conflicts
/// with age/value — not heartbeat-reported figures.</summary>
public sealed record IngestionStatusResponse(Guid DeviceId,
    long LastIngestedSequence, DateTimeOffset? LastIngestedAt,
    int AcceptedCount, int RejectedCount, int OpenConflictCount,
    DateTimeOffset? OldestPendingAt, decimal PendingValue,
    IReadOnlyList<OfflineIngestionResponse> Rejected);

public sealed record OfflineIngestionResponse(Guid Id, Guid DeviceId, Guid StoreId,
    Guid? TillId, string DocumentType, Guid ClientDocumentId, long DeviceSequence,
    string IdempotencyKey, string? InvoiceNumber, string Status,
    string? ReasonCode, string? Reason, Guid? ServerSaleId,
    DateOnly? BusinessDate, DateTimeOffset ClientCreatedAt,
    long? PackVersionUsed, decimal GrandTotal, int ConflictCount, int Attempts,
    DateTimeOffset FirstReceivedAt, DateTimeOffset LastReceivedAt)
{
    public static OfflineIngestionResponse From(OfflineIngestion e) => new(e.Id,
        e.DeviceId, e.StoreId, e.TillId, e.DocumentType, e.ClientDocumentId,
        e.DeviceSequence, e.IdempotencyKey, e.InvoiceNumber, e.Status,
        e.ReasonCode, e.Reason, e.ServerSaleId, e.BusinessDate, e.ClientCreatedAt,
        e.PackVersionUsed, e.GrandTotal, e.ConflictCount, e.Attempts,
        e.FirstReceivedAt, e.LastReceivedAt);
}

/// <summary>Bounded offline authority policy (S-E4.4), served to the device
/// so the till enforces the same limits the server audits against.
/// Defaults adopted Slice 5, reversible config (Pos:Offline*).</summary>
public sealed record OfflinePolicyResponse(
    decimal MaxSaleValue, decimal MaxQueuedValue, int MaxQueuedCount,
    double PackWarnAgeHours, double PackBlockAgeHours,
    decimal OfflineReturnCap, double LateAcceptHours, double ClockSkewMinutes,
    string? MinimumClientVersion = null); // Slice C G7 server version floor
