using Anaya.Shared.Kernel;
namespace Anaya.Inventory.Domain;
/// <summary>Slice 8 (S-E8.3): quantity of one batch at one store. Projection of
/// batch-tagged ledger rows; never negative, quarantined never exceeds qty.</summary>
public sealed class BatchBalance : IAuditable
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid SkuId { get; private set; }
    public Guid StoreId { get; private set; }
    public Guid BatchId { get; private set; }
    public decimal Qty { get; private set; }
    public decimal QuarantinedQty { get; private set; }
    public decimal AvailableQty => Qty - QuarantinedQty;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }
    private BatchBalance() { }
    private BatchBalance(Guid skuId, Guid storeId, Guid batchId)
    { Id = Guid.NewGuid(); SkuId = skuId; StoreId = storeId; BatchId = batchId; }
    public static Result<BatchBalance> Create(Guid skuId, Guid storeId, Guid batchId)
    {
        if (skuId == Guid.Empty || storeId == Guid.Empty || batchId == Guid.Empty)
            return Result<BatchBalance>.Failure(Errors.Validation("SkuId, StoreId and BatchId are required."));
        return Result<BatchBalance>.Success(new BatchBalance(skuId, storeId, batchId));
    }
    public Result Receive(decimal qty)
    {
        if (qty <= 0) return Result.Failure(Errors.Validation("Qty must be greater than zero."));
        Qty += qty; return Result.Success();
    }
    public Result Issue(decimal qty)
    {
        if (qty <= 0) return Result.Failure(Errors.Validation("Qty must be greater than zero."));
        if (qty > AvailableQty) return Result.Failure(Errors.Validation(
            $"Cannot issue {qty} from batch: only {AvailableQty} available (qty {Qty}, quarantined {QuarantinedQty}). Negative batch stock is disallowed."));
        Qty -= qty; return Result.Success();
    }
    public Result Adjust(decimal delta)
    {
        if (delta == 0) return Result.Failure(Errors.Validation("QtyDelta must not be zero."));
        if (Qty + delta < QuarantinedQty || Qty + delta < 0)
            return Result.Failure(Errors.Validation("Adjustment would take batch qty below quarantined/zero."));
        Qty += delta; return Result.Success();
    }
    /// <summary>Recall/expiry: hold every available unit. Returns qty held.</summary>
    public decimal QuarantineAllAvailable()
    { var q = AvailableQty; QuarantinedQty += q; return q; }
    public Result ReleaseQuarantined(decimal qty)
    {
        if (qty <= 0 || qty > QuarantinedQty) return Result.Failure(Errors.Validation("Cannot release more than quarantined batch qty."));
        QuarantinedQty -= qty; return Result.Success();
    }
}
