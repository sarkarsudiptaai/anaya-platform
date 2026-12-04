using Anaya.Orders.Domain;

namespace Anaya.Orders.Application;

public sealed record CreateOrderRequest(string OrderNumber, Guid ChannelId,
    Guid? B2bCustomerId, Guid? CustomerId, Guid? StoreId, DateOnly OrderDate,
    string IdempotencyKey);

public sealed record AddOrderLineRequest(Guid SkuId, decimal QtyOrdered, decimal UnitPrice);

public sealed record OrderResponse(Guid Id, string OrderNumber, Guid ChannelId,
    Guid? B2bCustomerId, Guid? CustomerId, Guid? StoreId, string Status,
    DateOnly OrderDate, decimal TotalAmount, string IdempotencyKey,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, int Version)
{
    public static OrderResponse From(Order e) => new(e.Id, e.OrderNumber, e.ChannelId,
        e.B2bCustomerId, e.CustomerId, e.StoreId, e.Status, e.OrderDate, e.TotalAmount,
        e.IdempotencyKey, e.CreatedAt, e.UpdatedAt, e.Version);
}

public sealed record OrderLineResponse(Guid Id, Guid OrderId, Guid SkuId, decimal QtyOrdered,
    decimal QtyAllocated, decimal QtyFulfilled, decimal UnitPrice, decimal LineTotal,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, int Version)
{
    public static OrderLineResponse From(OrderLine e) => new(e.Id, e.OrderId, e.SkuId,
        e.QtyOrdered, e.QtyAllocated, e.QtyFulfilled, e.UnitPrice, e.LineTotal,
        e.CreatedAt, e.UpdatedAt, e.Version);
}
