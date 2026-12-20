using Anaya.Inventory.Domain;

namespace Anaya.Inventory.Application;

public sealed record CreateAllocationRequest(Guid SkuId, Guid FromStoreId, Guid? ToStoreId,
    string? Channel, decimal Qty, string? AtpRuleRef);

public sealed record StockAllocationResponse(Guid Id, Guid SkuId, Guid FromStoreId,
    Guid? ToStoreId, string? Channel, decimal Qty, string Status, string? AtpRuleRef,
    DateTimeOffset CreatedAt, decimal QtyDispatched = 0, decimal QtyReceived = 0,
    decimal VarianceQty = 0, DateTimeOffset? DispatchedAt = null, DateTimeOffset? ReceivedAt = null)
{
    public static StockAllocationResponse From(StockAllocation e) => new(e.Id, e.SkuId,
        e.FromStoreId, e.ToStoreId, e.Channel, e.Qty, e.Status, e.AtpRuleRef, e.CreatedAt,
        e.QtyDispatched, e.QtyReceived, e.VarianceQty, e.DispatchedAt, e.ReceivedAt);
}
