using Anaya.Warehouse.Domain;
namespace Anaya.Warehouse.Application;
public sealed record LocationBalanceResponse(Guid Id, Guid WarehouseId, Guid LocationId,
    Guid SkuId, decimal Qty)
{
    public static LocationBalanceResponse From(LocationBalance e) =>
        new(e.Id, e.WarehouseId, e.LocationId, e.SkuId, e.Qty);
}
public sealed record ShortPickExceptionResponse(Guid Id, Guid PickId, Guid SkuId,
    Guid LocationId, decimal QtyOrdered, decimal QtyPicked, decimal ShortQty,
    string Status, string? Resolution)
{
    public static ShortPickExceptionResponse From(ShortPickException e) => new(e.Id, e.PickId,
        e.SkuId, e.LocationId, e.QtyOrdered, e.QtyPicked, e.ShortQty, e.Status, e.Resolution);
}
public sealed record GeneratePutawayWorkRequest(Guid GrnId, Guid WarehouseId,
    IReadOnlyList<GenerateWorkLine> Lines);
public sealed record GeneratePickWorkRequest(Guid OrderId, Guid WarehouseId,
    IReadOnlyList<GenerateWorkLine> Lines);
public sealed record GenerateWorkLine(Guid SkuId, decimal Qty);
public sealed record GenerateWorkResponse(Guid WorkId, string Kind,
    IReadOnlyList<GenerateWorkLineResult> Lines);
public sealed record GenerateWorkLineResult(Guid SkuId, decimal Qty, Guid? SuggestedLocationId,
    string SuggestionReason);
public sealed record LocationReconciliationResponse(Guid WarehouseId, Guid SkuId,
    decimal LocationTotalQty, decimal? StorePhysicalQty, decimal? VarianceQty,
    IReadOnlyList<LocationBalanceResponse> Lines);
public sealed record ResolveShortPickRequest(string Resolution);
