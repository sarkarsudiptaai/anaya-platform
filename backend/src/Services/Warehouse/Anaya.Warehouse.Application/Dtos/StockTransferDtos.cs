using Anaya.Warehouse.Domain;

namespace Anaya.Warehouse.Application;

public sealed record CreateStockTransferRequest(string TransferNumber, Guid FromStoreId,
    Guid ToStoreId, string? IdempotencyKey);

public sealed record AddStockTransferLineRequest(Guid SkuId, decimal Qty);

public sealed record ReceiveStockTransferLineRequest(Guid TransferLineId, decimal QtyReceived);

public sealed record ReceiveStockTransferRequest(
    IReadOnlyList<ReceiveStockTransferLineRequest> Lines);

public sealed record StockTransferResponse(Guid Id, string TransferNumber, Guid FromStoreId,
    Guid ToStoreId, string Status, string? IdempotencyKey, DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt, int Version)
{
    public static StockTransferResponse From(StockTransfer e) => new(e.Id, e.TransferNumber,
        e.FromStoreId, e.ToStoreId, e.Status, e.IdempotencyKey, e.CreatedAt, e.UpdatedAt,
        e.Version);
}

public sealed record StockTransferLineResponse(Guid Id, Guid TransferId, Guid SkuId, decimal Qty,
    decimal QtyReceived, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, int Version)
{
    public static StockTransferLineResponse From(StockTransferLine e) => new(e.Id, e.TransferId,
        e.SkuId, e.Qty, e.QtyReceived, e.CreatedAt, e.UpdatedAt, e.Version);
}
