using Anaya.Shared.Kernel;

namespace Anaya.Procurement.Domain;

/// <summary>
/// A goods receipt note recording stock received against a purchase order.
/// Lifecycle: DRAFT → QC_PENDING → POSTED (accepted quantities flow into the
/// purchase order lines and, via the ProcurementGoodsReceived event, into
/// stock) or REJECTED from DRAFT/QC_PENDING. Reversal, never edit, for posted
/// documents: a posted GRN is corrected with a supplier return, not an edit.
/// </summary>
public sealed class GoodsReceipt : IAuditable
{
    public const string Draft = "DRAFT";
    public const string QcPending = "QC_PENDING";
    public const string Posted = "POSTED";
    public const string Rejected = "REJECTED";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public string GrnNumber { get; private set; } = string.Empty;
    public Guid PoId { get; private set; }
    /// <summary>References identity.stores; no FK across services.</summary>
    public Guid StoreId { get; private set; }
    public DateOnly ReceivedDate { get; private set; }
    public string Status { get; private set; } = Draft;
    public string? IdempotencyKey { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // EF Core.
    private GoodsReceipt()
    {
    }

    private GoodsReceipt(string grnNumber, Guid poId, Guid storeId, DateOnly receivedDate, string? idempotencyKey)
    {
        Id = Guid.NewGuid();
        GrnNumber = grnNumber;
        PoId = poId;
        StoreId = storeId;
        ReceivedDate = receivedDate;
        IdempotencyKey = idempotencyKey;
    }

    public static Result<GoodsReceipt> Create(string grnNumber, Guid poId, Guid storeId,
        DateOnly receivedDate, string? idempotencyKey)
    {
        if (string.IsNullOrWhiteSpace(grnNumber))
        {
            return Result<GoodsReceipt>.Failure(Errors.Validation("GRN number is required."));
        }

        if (poId == Guid.Empty)
        {
            return Result<GoodsReceipt>.Failure(Errors.Validation("PoId is required."));
        }

        if (storeId == Guid.Empty)
        {
            return Result<GoodsReceipt>.Failure(Errors.Validation("StoreId is required."));
        }

        if (receivedDate == default)
        {
            return Result<GoodsReceipt>.Failure(Errors.Validation("ReceivedDate is required."));
        }

        return Result<GoodsReceipt>.Success(new GoodsReceipt(grnNumber.Trim(), poId, storeId,
            receivedDate, string.IsNullOrWhiteSpace(idempotencyKey) ? null : idempotencyKey.Trim()));
    }

    public Result SubmitForQc()
    {
        if (Status != Draft)
        {
            return Result.Failure(Errors.Validation($"Only a DRAFT goods receipt can be submitted for QC (current status: {Status})."));
        }

        Status = QcPending;
        return Result.Success();
    }

    public Result Post()
    {
        if (Status != QcPending)
        {
            return Result.Failure(Errors.Validation($"Only a QC_PENDING goods receipt can be posted (current status: {Status})."));
        }

        Status = Posted;
        return Result.Success();
    }

    public Result Reject()
    {
        if (Status is not (Draft or QcPending))
        {
            return Result.Failure(Errors.Validation($"Only a DRAFT or QC_PENDING goods receipt can be rejected (current status: {Status})."));
        }

        Status = Rejected;
        return Result.Success();
    }
}
