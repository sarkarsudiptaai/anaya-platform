using Anaya.Orders.Domain;

namespace Anaya.Orders.Application;

public sealed record CreateDeliveryRequest(Guid FulfilmentId, string Courier,
    string? TrackingNumber);

public sealed record DeliveryResponse(Guid Id, Guid FulfilmentId, string Courier,
    string? TrackingNumber, string Status, DateTimeOffset? DeliveredAt,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, int Version,
    string? RiderName = null, int AttemptCount = 0, string? FailureReason = null,
    string? PodRecipientName = null, bool PodOtpVerified = false,
    decimal CodAmountDue = 0)
{
    public static DeliveryResponse From(Delivery e) => new(e.Id, e.FulfilmentId, e.Courier,
        e.TrackingNumber, e.Status, e.DeliveredAt, e.CreatedAt, e.UpdatedAt, e.Version,
        e.RiderName, e.AttemptCount, e.FailureReason, e.PodRecipientName,
        e.PodOtpVerified, e.CodAmountDue);
}
