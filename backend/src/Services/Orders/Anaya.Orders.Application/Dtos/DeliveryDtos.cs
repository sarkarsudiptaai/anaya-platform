using Anaya.Orders.Domain;

namespace Anaya.Orders.Application;

public sealed record CreateDeliveryRequest(Guid FulfilmentId, string Courier,
    string? TrackingNumber);

public sealed record DeliveryResponse(Guid Id, Guid FulfilmentId, string Courier,
    string? TrackingNumber, string Status, DateTimeOffset? DeliveredAt,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, int Version)
{
    public static DeliveryResponse From(Delivery e) => new(e.Id, e.FulfilmentId, e.Courier,
        e.TrackingNumber, e.Status, e.DeliveredAt, e.CreatedAt, e.UpdatedAt, e.Version);
}
