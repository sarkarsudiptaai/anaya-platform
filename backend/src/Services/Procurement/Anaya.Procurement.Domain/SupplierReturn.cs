using Anaya.Shared.Kernel;

namespace Anaya.Procurement.Domain;

/// <summary>
/// Goods sent back to a supplier, for example rejected stock from a posted
/// goods receipt. Lifecycle: DRAFT → APPROVED → COMPLETED. Completion is this
/// service's record that the goods left; the stock movement itself is
/// Inventory's, via the ProcurementSupplierReturnCompleted event.
/// <see cref="StoreId"/> is copied from the GRN at create (integration pass
/// §8 L11, 2026-12-19): the goods being returned are exactly goods the GRN
/// leg posted into that store, so completion can name the store the stock
/// leaves without Inventory guessing or reading back across services.
/// </summary>
public sealed class SupplierReturn : IAuditable
{
    public const string Draft = "DRAFT";
    public const string Approved = "APPROVED";
    public const string Completed = "COMPLETED";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid GrnId { get; private set; }
    /// <summary>References identity.stores; no FK across services. Copied from the GRN at create.</summary>
    public Guid StoreId { get; private set; }
    /// <summary>References catalog.skus; no FK across services.</summary>
    public Guid SkuId { get; private set; }
    public decimal Qty { get; private set; }
    public string ReasonCode { get; private set; } = string.Empty;
    public string Status { get; private set; } = Draft;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // EF Core.
    private SupplierReturn()
    {
    }

    private SupplierReturn(Guid grnId, Guid storeId, Guid skuId, decimal qty, string reasonCode)
    {
        Id = Guid.NewGuid();
        GrnId = grnId;
        StoreId = storeId;
        SkuId = skuId;
        Qty = qty;
        ReasonCode = reasonCode;
    }

    public static Result<SupplierReturn> Create(Guid grnId, Guid storeId, Guid skuId, decimal qty, string reasonCode)
    {
        if (grnId == Guid.Empty)
        {
            return Result<SupplierReturn>.Failure(Errors.Validation("GrnId is required."));
        }

        if (storeId == Guid.Empty)
        {
            return Result<SupplierReturn>.Failure(Errors.Validation("StoreId is required."));
        }

        if (skuId == Guid.Empty)
        {
            return Result<SupplierReturn>.Failure(Errors.Validation("SkuId is required."));
        }

        if (qty <= 0)
        {
            return Result<SupplierReturn>.Failure(Errors.Validation("Qty must be greater than zero."));
        }

        if (string.IsNullOrWhiteSpace(reasonCode))
        {
            return Result<SupplierReturn>.Failure(Errors.Validation("ReasonCode is required."));
        }

        return Result<SupplierReturn>.Success(new SupplierReturn(grnId, storeId, skuId, qty, reasonCode.Trim()));
    }

    public Result Approve()
    {
        if (Status != Draft)
        {
            return Result.Failure(Errors.Validation($"Only a DRAFT supplier return can be approved (current status: {Status})."));
        }

        Status = Approved;
        return Result.Success();
    }

    public Result Complete()
    {
        if (Status != Approved)
        {
            return Result.Failure(Errors.Validation($"Only an APPROVED supplier return can be completed (current status: {Status})."));
        }

        Status = Completed;
        return Result.Success();
    }
}
