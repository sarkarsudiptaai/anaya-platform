using Anaya.Warehouse.Domain;

namespace Anaya.Warehouse.Application;

public sealed record CreatePutawayRequest(Guid GrnId, Guid WarehouseId, DateOnly? PutawayDate);

public sealed record AddPutawayLineRequest(Guid SkuId, Guid LocationId, decimal Qty);

public sealed record PutawayResponse(Guid Id, Guid GrnId, Guid WarehouseId, string Status,
    DateOnly? PutawayDate, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, int Version)
{
    public static PutawayResponse From(Putaway e) => new(e.Id, e.GrnId, e.WarehouseId, e.Status,
        e.PutawayDate, e.CreatedAt, e.UpdatedAt, e.Version);
}

public sealed record PutawayLineResponse(Guid Id, Guid PutawayId, Guid SkuId, Guid LocationId,
    decimal Qty, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, int Version)
{
    public static PutawayLineResponse From(PutawayLine e) => new(e.Id, e.PutawayId, e.SkuId,
        e.LocationId, e.Qty, e.CreatedAt, e.UpdatedAt, e.Version);
}
