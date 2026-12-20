using Anaya.Shared.Kernel;

namespace Anaya.Planning.Domain;

/// <summary>
/// A system-suggested replenishment quantity for one SKU at one store.
/// The DDL records the suggestion and its state — it does not state how
/// a suggestion is derived, so no replenishment algorithm is invented
/// here. A suggestion is a proposal a person approves or rejects; it
/// never orders stock by itself. Approval creates a follow-on purchase
/// order elsewhere — this service only records that the suggestion was
/// approved, and later that it was ordered. Human approval is Anaya's
/// non-negotiable for anything that changes stock.
/// </summary>
public sealed class ReplenishmentSuggestion : IAuditable
{
    public const string Pending = "PENDING";
    public const string Approved = "APPROVED";
    public const string Rejected = "REJECTED";
    public const string Ordered = "ORDERED";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid SkuId { get; private set; }
    public Guid StoreId { get; private set; }
    public decimal SuggestedQty { get; private set; }
    public string? Reason { get; private set; }
    public string Status { get; private set; } = Pending;
    public Guid? ApprovedBy { get; private set; }
    // Slice 8 linkage (S-E8.5): where the approved suggestion should land.
    public string SourceKind { get; private set; } = "PO";
    public Guid? SupplierId { get; private set; }
    public Guid? FromStoreId { get; private set; }
    public Guid? ParameterId { get; private set; }
    public Guid? LinkedDocumentId { get; private set; }
    public decimal? AtpAtSignal { get; private set; }
    public decimal? InTransitAtSignal { get; private set; }
    public void SetLinkage(string sourceKind, Guid? supplierId, Guid? fromStoreId,
        Guid? parameterId, decimal? atp, decimal? inTransit)
    {
        SourceKind = sourceKind; SupplierId = supplierId; FromStoreId = fromStoreId;
        ParameterId = parameterId; AtpAtSignal = atp; InTransitAtSignal = inTransit;
    }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // EF Core.
    private ReplenishmentSuggestion()
    {
    }

    private ReplenishmentSuggestion(Guid skuId, Guid storeId, decimal suggestedQty,
        string? reason)
    {
        Id = Guid.NewGuid();
        SkuId = skuId;
        StoreId = storeId;
        SuggestedQty = suggestedQty;
        Reason = reason;
    }

    public static Result<ReplenishmentSuggestion> Create(Guid skuId, Guid storeId,
        decimal suggestedQty, string? reason)
    {
        if (skuId == Guid.Empty)
        {
            return Result<ReplenishmentSuggestion>.Failure(Errors.Validation(
                "SkuId is required."));
        }

        if (storeId == Guid.Empty)
        {
            return Result<ReplenishmentSuggestion>.Failure(Errors.Validation(
                "StoreId is required."));
        }

        if (suggestedQty <= 0)
        {
            return Result<ReplenishmentSuggestion>.Failure(Errors.Validation(
                "SuggestedQty must be greater than zero."));
        }

        return Result<ReplenishmentSuggestion>.Success(new ReplenishmentSuggestion(
            skuId, storeId, suggestedQty,
            string.IsNullOrWhiteSpace(reason) ? null : reason.Trim()));
    }

    /// <summary>A person approves the suggestion. The approver's id travels in the command (from the JWT sub claim, the Procurement approver pattern).</summary>
    public Result Approve(Guid approvedBy)
    {
        if (Status != Pending)
        {
            return Result.Failure(Errors.Validation(
                "Only a PENDING suggestion can be approved."));
        }

        if (approvedBy == Guid.Empty)
        {
            return Result.Failure(Errors.Validation("ApprovedBy is required."));
        }

        Status = Approved;
        ApprovedBy = approvedBy;
        return Result.Success();
    }

    /// <summary>A person rejects the suggestion.</summary>
    public Result Reject()
    {
        if (Status != Pending)
        {
            return Result.Failure(Errors.Validation(
                "Only a PENDING suggestion can be rejected."));
        }

        Status = Rejected;
        return Result.Success();
    }

    /// <summary>Records that the follow-on purchase order was created. The suggestion itself never orders stock.</summary>
    public Result MarkOrdered(Guid? linkedDocumentId = null)
    {
        LinkedDocumentId = linkedDocumentId ?? LinkedDocumentId;
        if (Status != Approved)
        {
            return Result.Failure(Errors.Validation(
                "Only an APPROVED suggestion can be marked ordered."));
        }

        Status = Ordered;
        return Result.Success();
    }
}
