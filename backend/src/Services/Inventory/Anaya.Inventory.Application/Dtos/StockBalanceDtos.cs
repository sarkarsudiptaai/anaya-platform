using Anaya.Inventory.Domain;

namespace Anaya.Inventory.Application;

/// <summary>
/// Direct manual transfer between stores. NOT the quantity leg of a
/// Warehouse stock-transfer document — that movement posts from the
/// dispatch/receipt events (integration pass §8 L12/L13); using this for a
/// transfer document too would double-post.
/// </summary>
public sealed record TransferStockRequest(Guid FromStoreId, Guid ToStoreId, Guid SkuId,
    decimal Qty, Guid? BatchId, string? IdempotencyKey);

public sealed record QuarantineStockRequest(Guid SkuId, Guid StoreId, decimal Qty,
    string? ReasonCode, Guid? BatchId);

public sealed record ReleaseQuarantineRequest(Guid SkuId, Guid StoreId, decimal Qty);

public sealed record DisposeQuarantinedStockRequest(Guid SkuId, Guid StoreId, decimal Qty,
    string ReasonCode);

public sealed record StockBalanceResponse(Guid Id, Guid SkuId, Guid StoreId,
    decimal PhysicalQty, decimal ReservedQty, decimal AllocatedQty, decimal QuarantinedQty,
    decimal AvailableQty, DateTimeOffset UpdatedAt, decimal InTransitQty = 0)
{
    public static StockBalanceResponse From(StockBalance e) => new(e.Id, e.SkuId, e.StoreId,
        e.PhysicalQty, e.ReservedQty, e.AllocatedQty, e.QuarantinedQty, e.AvailableQty,
        e.UpdatedAt, e.InTransitQty);
}

/// <summary>
/// Available to promise for one (SKU, store) pair:
/// <c>Available = Physical − Reserved − Allocated − Quarantined</c>.
/// In-transit stock is never promised.
/// </summary>
public sealed record AvailableToPromiseResponse(Guid SkuId, Guid StoreId,
    decimal PhysicalQty, decimal ReservedQty, decimal AllocatedQty, decimal QuarantinedQty,
    decimal AvailableQty, decimal InTransitQty = 0)
{
    public static AvailableToPromiseResponse From(StockBalance e) => new(e.SkuId, e.StoreId,
        e.PhysicalQty, e.ReservedQty, e.AllocatedQty, e.QuarantinedQty, e.Available(), e.InTransitQty);
}

public sealed record TransferStockResponse(Guid OutLedgerId, Guid InLedgerId, Guid SkuId,
    Guid FromStoreId, Guid ToStoreId, decimal Qty, DateTimeOffset CreatedAt);
