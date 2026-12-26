using Anaya.Warehouse.Domain;

namespace Anaya.Warehouse.Application;

public sealed record CreateStorageLocationRequest(Guid WarehouseId, string Code, string? Zone,
    decimal? Capacity, Guid? ParentLocationId = null, string? Kind = null);

public sealed record UpdateStorageLocationRequest(string? Zone, decimal? Capacity,
    Guid? ParentLocationId = null, string? Kind = null);

public sealed record StorageLocationResponse(Guid Id, Guid WarehouseId, string Code,
    string? Zone, decimal? Capacity, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt,
    int Version, Guid? ParentLocationId = null, string Kind = "BIN")
{
    public static StorageLocationResponse From(StorageLocation e) => new(e.Id, e.WarehouseId,
        e.Code, e.Zone, e.Capacity, e.CreatedAt, e.UpdatedAt, e.Version,
        e.ParentLocationId, e.Kind);
}
