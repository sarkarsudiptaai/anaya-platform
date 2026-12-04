using Anaya.Inventory.Domain;

namespace Anaya.Inventory.Application;

public sealed record CreateReservationRequest(Guid SkuId, Guid StoreId, string SourceType,
    Guid SourceId, decimal Qty, DateTimeOffset? ExpiresAt);

public sealed record StockReservationResponse(Guid Id, Guid SkuId, Guid StoreId,
    string SourceType, Guid SourceId, decimal Qty, string Status,
    DateTimeOffset? ExpiresAt, DateTimeOffset CreatedAt)
{
    public static StockReservationResponse From(StockReservation e) => new(e.Id, e.SkuId,
        e.StoreId, e.SourceType, e.SourceId, e.Qty, e.Status, e.ExpiresAt, e.CreatedAt);
}
