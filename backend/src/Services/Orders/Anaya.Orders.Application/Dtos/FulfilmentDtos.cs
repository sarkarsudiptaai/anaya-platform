using Anaya.Orders.Domain;

namespace Anaya.Orders.Application;

public sealed record CreateFulfilmentRequest(Guid OrderId, Guid? WarehouseId);

public sealed record AddFulfilmentLineRequest(Guid OrderLineId, decimal Qty);

public sealed record FulfilmentResponse(Guid Id, Guid OrderId, Guid? WarehouseId,
    string Status, DateTimeOffset? ShippedAt, DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt, int Version)
{
    public static FulfilmentResponse From(Fulfilment e) => new(e.Id, e.OrderId,
        e.WarehouseId, e.Status, e.ShippedAt, e.CreatedAt, e.UpdatedAt, e.Version);
}

public sealed record FulfilmentLineResponse(Guid Id, Guid FulfilmentId, Guid OrderLineId,
    decimal Qty, DateTimeOffset CreatedAt)
{
    public static FulfilmentLineResponse From(FulfilmentLine e) => new(e.Id,
        e.FulfilmentId, e.OrderLineId, e.Qty, e.CreatedAt);
}
