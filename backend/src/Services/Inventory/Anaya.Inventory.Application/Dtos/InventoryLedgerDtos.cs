using Anaya.Inventory.Domain;

namespace Anaya.Inventory.Application;

public sealed record InventoryLedgerResponse(Guid Id, Guid SkuId, Guid StoreId,
    string DocumentType, Guid DocumentId, string? DocumentNumber, string MovementType,
    decimal Qty, Guid? UomId, Guid? BatchId, string? IdempotencyKey, DateTimeOffset CreatedAt)
{
    public static InventoryLedgerResponse From(InventoryLedger e) => new(e.Id, e.SkuId,
        e.StoreId, e.DocumentType, e.DocumentId, e.DocumentNumber, e.MovementType,
        e.Qty, e.UomId, e.BatchId, e.IdempotencyKey, e.CreatedAt);
}
