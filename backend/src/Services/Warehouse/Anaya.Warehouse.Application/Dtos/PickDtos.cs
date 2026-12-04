using Anaya.Warehouse.Domain;

namespace Anaya.Warehouse.Application;

public sealed record CreatePickRequest(Guid OrderId, Guid WarehouseId, Guid? Picker);

public sealed record AddPickLineRequest(Guid SkuId, Guid LocationId, decimal QtyPicked);

public sealed record PickResponse(Guid Id, Guid OrderId, Guid WarehouseId, string Status,
    Guid? Picker, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, int Version)
{
    public static PickResponse From(Pick e) => new(e.Id, e.OrderId, e.WarehouseId, e.Status,
        e.Picker, e.CreatedAt, e.UpdatedAt, e.Version);
}

public sealed record PickLineResponse(Guid Id, Guid PickId, Guid SkuId, Guid LocationId,
    decimal QtyPicked, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, int Version)
{
    public static PickLineResponse From(PickLine e) => new(e.Id, e.PickId, e.SkuId,
        e.LocationId, e.QtyPicked, e.CreatedAt, e.UpdatedAt, e.Version);
}
