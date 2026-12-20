using Anaya.Inventory.Domain;

namespace Anaya.Inventory.Application;

public sealed record CreateAdjustmentRequest(Guid SkuId, Guid StoreId, decimal QtyDelta,
    string ReasonCode, Guid? BatchId = null);

public sealed record StockAdjustmentResponse(Guid Id, Guid SkuId, Guid StoreId,
    decimal QtyDelta, string ReasonCode, string Status, Guid? ApprovedBy,
    DateTimeOffset CreatedAt)
{
    public static StockAdjustmentResponse From(StockAdjustment e) => new(e.Id, e.SkuId,
        e.StoreId, e.QtyDelta, e.ReasonCode, e.Status, e.ApprovedBy, e.CreatedAt);
}
