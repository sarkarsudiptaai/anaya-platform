using Anaya.Shared.Kernel;
namespace Anaya.Inventory.Domain;
/// <summary>Slice 8 (S-E8.13): weighted-average cost per SKU/store (Gate G1,
/// NOT FIFO). Separate from the quantities-only ledger. Receipts with a known
/// unit cost re-average; issues snapshot COGS at current WAC and never change
/// it. A receipt with unknown cost keeps the prior WAC and is flagged via
/// CostKnown=false on the movement snapshot — never a silent zero-cost truth.</summary>
public sealed class StockValuation : IAuditable
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid SkuId { get; private set; }
    public Guid StoreId { get; private set; }
    public decimal QtyOnHand { get; private set; }
    public decimal WeightedAverageCost { get; private set; }
    public decimal TotalValue => Math.Round(QtyOnHand * WeightedAverageCost, 4);
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }
    private StockValuation() { }
    private StockValuation(Guid skuId, Guid storeId)
    { Id = Guid.NewGuid(); SkuId = skuId; StoreId = storeId; }
    public static Result<StockValuation> Create(Guid skuId, Guid storeId)
    {
        if (skuId == Guid.Empty || storeId == Guid.Empty)
            return Result<StockValuation>.Failure(Errors.Validation("SkuId and StoreId are required."));
        return Result<StockValuation>.Success(new StockValuation(skuId, storeId));
    }
    public Result Receive(decimal qty, decimal? unitCost)
    {
        if (qty <= 0) return Result.Failure(Errors.Validation("Qty must be greater than zero."));
        if (unitCost is < 0) return Result.Failure(Errors.Validation("UnitCost must not be negative."));
        if (unitCost.HasValue)
        {
            var newQty = QtyOnHand + qty;
            WeightedAverageCost = newQty == 0 ? unitCost.Value
                : Math.Round((QtyOnHand * WeightedAverageCost + qty * unitCost.Value) / newQty, 4);
        }
        QtyOnHand += qty; return Result.Success();
    }
    /// <summary>Issues at WAC; returns COGS amount. Qty may exceed valued qty
    /// only down to zero valued qty (pre-valuation stock) — COGS still priced.</summary>
    public Result<decimal> Issue(decimal qty)
    {
        if (qty <= 0) return Result<decimal>.Failure(Errors.Validation("Qty must be greater than zero."));
        var cogs = Math.Round(qty * WeightedAverageCost, 4);
        QtyOnHand = Math.Max(0, QtyOnHand - qty);
        return Result<decimal>.Success(cogs);
    }
    public Result Adjust(decimal delta, decimal? unitCost)
        => delta > 0 ? Receive(delta, unitCost) : Issue(-delta).IsSuccess
            ? Result.Success() : Result.Failure(Errors.Validation("Invalid adjustment."));
}
/// <summary>Append-only COGS/valuation movement snapshot (Finance/Reporting feed).</summary>
public sealed class CogsSnapshot : IHasTenant, IHasCreatedAt
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid SkuId { get; private set; }
    public Guid StoreId { get; private set; }
    public string DocumentType { get; private set; } = string.Empty;
    public Guid DocumentId { get; private set; }
    public decimal Qty { get; private set; }
    public decimal UnitCost { get; private set; }
    public decimal Amount { get; private set; }
    public bool CostKnown { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    private CogsSnapshot() { }
    public static CogsSnapshot Create(Guid skuId, Guid storeId, string docType, Guid docId,
        decimal qty, decimal unitCost, bool costKnown) => new()
    {
        Id = Guid.NewGuid(), SkuId = skuId, StoreId = storeId, DocumentType = docType,
        DocumentId = docId, Qty = qty, UnitCost = unitCost,
        Amount = Math.Round(qty * unitCost, 4), CostKnown = costKnown,
    };
}
