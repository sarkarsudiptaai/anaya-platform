using Anaya.Warehouse.Domain;

namespace Anaya.Warehouse.Application;

public sealed record CreateStorageLocationRequest(Guid WarehouseId, string Code, string? Zone,
    decimal? Capacity);

public sealed record UpdateStorageLocationRequest(string? Zone, decimal? Capacity);

public sealed record StorageLocationResponse(Guid Id, Guid WarehouseId, string Code,
    string? Zone, decimal? Capacity, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt,
    int Version)
{
    public static StorageLocationResponse From(StorageLocation e) => new(e.Id, e.WarehouseId,
        e.Code, e.Zone, e.Capacity, e.CreatedAt, e.UpdatedAt, e.Version);
}
