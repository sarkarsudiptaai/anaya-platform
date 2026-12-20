using Anaya.Inventory.Domain;

namespace Anaya.Inventory.Application;

public sealed record CreateCycleCountRequest(Guid StoreId, DateOnly CountDate, Guid? CountedBy);

public sealed record AddCycleCountLineRequest(Guid SkuId, decimal SystemQty, decimal CountedQty, Guid? BatchId = null);

public sealed record CycleCountResponse(Guid Id, Guid StoreId, DateOnly CountDate,
    string Status, Guid? CountedBy, DateTimeOffset CreatedAt)
{
    public static CycleCountResponse From(CycleCount e) => new(e.Id, e.StoreId, e.CountDate,
        e.Status, e.CountedBy, e.CreatedAt);
}

public sealed record CycleCountLineResponse(Guid Id, Guid CycleCountId, Guid SkuId,
    decimal SystemQty, decimal CountedQty, decimal VarianceQty, DateTimeOffset CreatedAt)
{
    public static CycleCountLineResponse From(CycleCountLine e) => new(e.Id, e.CycleCountId,
        e.SkuId, e.SystemQty, e.CountedQty, e.VarianceQty, e.CreatedAt);
}
