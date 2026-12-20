using Anaya.Shared.Kernel;

namespace Anaya.Inventory.Domain;

/// <summary>
/// Manual stock correction. An adjustment never edits a past ledger row: it
/// goes DRAFT → PENDING_APPROVAL → APPROVED → POSTED, and posting is what
/// writes the ADJUSTMENT ledger row and moves the balance. A rejected
/// adjustment ends at REJECTED. The approver is a person (the Api passes the
/// JWT subject); the handler never knows the current user.
/// </summary>
public sealed class StockAdjustment : IAuditable
{
    public const string Draft = "DRAFT";
    public const string PendingApproval = "PENDING_APPROVAL";
    public const string Approved = "APPROVED";
    public const string Posted = "POSTED";
    public const string Rejected = "REJECTED";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    /// <summary>References catalog.skus; no FK across services.</summary>
    public Guid SkuId { get; private set; }
    /// <summary>References identity.stores; no FK across services.</summary>
    public Guid StoreId { get; private set; }
    /// <summary>Signed delta: positive adds stock, negative removes it. Never zero.</summary>
    public decimal QtyDelta { get; private set; }
    /// <summary>Must name a row in reason_codes (category ADJUSTMENT); checked in the handler.</summary>
    public string ReasonCode { get; private set; } = string.Empty;
    public string Status { get; private set; } = Draft;
    public Guid? ApprovedBy { get; private set; }
    public Guid? BatchId { get; private set; }
    /// <summary>Adopted tier threshold (reversible): |qty| at/above needs high-tier approver.</summary>
    public const decimal HighTierQtyThreshold = 100m;
    public bool RequiresHighTierApproval => Math.Abs(QtyDelta) >= HighTierQtyThreshold;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // EF Core.
    private StockAdjustment()
    {
    }

    private StockAdjustment(Guid skuId, Guid storeId, decimal qtyDelta, string reasonCode)
    {
        Id = Guid.NewGuid();
        SkuId = skuId;
        StoreId = storeId;
        QtyDelta = qtyDelta;
        ReasonCode = reasonCode;
    }

    public static Result<StockAdjustment> Create(Guid skuId, Guid storeId, decimal qtyDelta,
        string reasonCode, Guid? batchId = null)
    {
        if (skuId == Guid.Empty)
        {
            return Result<StockAdjustment>.Failure(Errors.Validation("SkuId is required."));
        }

        if (storeId == Guid.Empty)
        {
            return Result<StockAdjustment>.Failure(Errors.Validation("StoreId is required."));
        }

        if (qtyDelta == 0)
        {
            return Result<StockAdjustment>.Failure(Errors.Validation(
                "QtyDelta must not be zero."));
        }

        if (string.IsNullOrWhiteSpace(reasonCode))
        {
            return Result<StockAdjustment>.Failure(Errors.Validation("ReasonCode is required."));
        }

        var created = new StockAdjustment(skuId, storeId, qtyDelta, reasonCode.Trim());
        created.BatchId = batchId;
        return Result<StockAdjustment>.Success(created);
    }

    public Result SubmitForApproval()
    {
        if (Status != Draft)
        {
            return Result.Failure(Errors.Validation(
                $"Only a DRAFT adjustment can be submitted for approval (current status: {Status})."));
        }

        Status = PendingApproval;
        return Result.Success();
    }

    public Result Approve(Guid approvedBy, bool hasHighTierApproval = false)
    {
        if (CreatedBy.HasValue && CreatedBy.Value == approvedBy)
            return Result.Failure(Errors.Validation("Creator cannot approve their own stock adjustment (segregation of duties)."));
        if (RequiresHighTierApproval && !hasHighTierApproval)
            return Result.Failure(Errors.Validation(
                $"Adjustment of {QtyDelta} needs a high-tier approver (inventory.adjust.approve.high)."));
        if (Status != PendingApproval)
        {
            return Result.Failure(Errors.Validation(
                $"Only a PENDING_APPROVAL adjustment can be approved (current status: {Status})."));
        }

        if (approvedBy == Guid.Empty)
        {
            return Result.Failure(Errors.Validation("ApprovedBy is required."));
        }

        ApprovedBy = approvedBy;
        Status = Approved;
        return Result.Success();
    }

    public Result Reject()
    {
        if (Status != PendingApproval)
        {
            return Result.Failure(Errors.Validation(
                $"Only a PENDING_APPROVAL adjustment can be rejected (current status: {Status})."));
        }

        Status = Rejected;
        return Result.Success();
    }

    public Result Post()
    {
        if (Status != Approved)
        {
            return Result.Failure(Errors.Validation(
                $"Only an APPROVED adjustment can be posted (current status: {Status})."));
        }

        Status = Posted;
        return Result.Success();
    }
}
