using Anaya.Orders.Domain;

namespace Anaya.Orders.Application;

public sealed record CreateOrderRequest(string OrderNumber, Guid ChannelId,
    Guid? B2bCustomerId, Guid? CustomerId, Guid? StoreId, DateOnly OrderDate,
    string IdempotencyKey);

public sealed record AddOrderLineRequest(Guid SkuId, decimal QtyOrdered, decimal UnitPrice,
    decimal? TaxRatePercent = null, string? HsnCode = null);

public sealed record OrderResponse(Guid Id, string OrderNumber, Guid ChannelId,
    Guid? B2bCustomerId, Guid? CustomerId, Guid? StoreId, string Status,
    DateOnly OrderDate, decimal TotalAmount, string IdempotencyKey,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, int Version,
    string FulfilmentType = "STANDARD", string PaymentMode = "PREPAID",
    string? DeliveryPincode = null, Guid? DeliverySlotId = null,
    decimal DeliveryCharge = 0, decimal CodFee = 0, DateOnly? PromiseDate = null)
{
    public static OrderResponse From(Order e) => new(e.Id, e.OrderNumber, e.ChannelId,
        e.B2bCustomerId, e.CustomerId, e.StoreId, e.Status, e.OrderDate, e.TotalAmount,
        e.IdempotencyKey, e.CreatedAt, e.UpdatedAt, e.Version, e.FulfilmentType,
        e.PaymentMode, e.DeliveryPincode, e.DeliverySlotId, e.DeliveryCharge,
        e.CodFee, e.PromiseDate);
}

public sealed record OrderLineResponse(Guid Id, Guid OrderId, Guid SkuId, decimal QtyOrdered,
    decimal QtyAllocated, decimal QtyFulfilled, decimal UnitPrice, decimal LineTotal,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, int Version,
    decimal? TaxRatePercent = null, string? HsnCode = null, decimal QtyDelivered = 0,
    decimal QtyRefused = 0, decimal QtyDamaged = 0, decimal QtyBackordered = 0)
{
    public static OrderLineResponse From(OrderLine e) => new(e.Id, e.OrderId, e.SkuId,
        e.QtyOrdered, e.QtyAllocated, e.QtyFulfilled, e.UnitPrice, e.LineTotal,
        e.CreatedAt, e.UpdatedAt, e.Version, e.TaxRatePercent, e.HsnCode,
        e.QtyDelivered, e.QtyRefused, e.QtyDamaged, e.QtyBackordered);
}
