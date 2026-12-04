using Anaya.Warehouse.Domain;

namespace Anaya.Warehouse.Application;

public sealed record CreateWarehouseRequest(string Code, string Name, Guid? StoreId,
    string? Address);

public sealed record UpdateWarehouseRequest(string Name, Guid? StoreId, string? Address);

public sealed record WarehouseResponse(Guid Id, string Code, string Name, Guid? StoreId,
    string? Address, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, int Version)
{
    public static WarehouseResponse From(Domain.Warehouse e) => new(e.Id, e.Code, e.Name, e.StoreId,
        e.Address, e.CreatedAt, e.UpdatedAt, e.Version);
}
