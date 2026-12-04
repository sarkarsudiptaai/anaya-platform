using Anaya.Shared.Kernel;

namespace Anaya.Orders.Domain;

/// <summary>
/// Courier delivery for a fulfilment, with tracking and delivery time.
/// Lifecycle: CREATED → IN_TRANSIT → DELIVERED, FAILED from CREATED or
/// IN_TRANSIT. A delivery can only be created once its fulfilment has been
/// dispatched (courier handover happens at dispatch). Marking the delivery
/// delivered also marks its fulfilment delivered.
/// </summary>
public sealed class Delivery : IAuditable
{
    public const string Created = "CREATED";
    public const string InTransit = "IN_TRANSIT";
    public const string Delivered = "DELIVERED";
    public const string Failed = "FAILED";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    /// <summary>References fulfilments; in-service FK.</summary>
    public Guid FulfilmentId { get; private set; }
    public string Courier { get; private set; } = string.Empty;
    public string? TrackingNumber { get; private set; }
    public string Status { get; private set; } = Created;
    public DateTimeOffset? DeliveredAt { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // EF Core.
    private Delivery()
    {
    }

    private Delivery(Guid fulfilmentId, string courier, string? trackingNumber)
    {
        Id = Guid.NewGuid();
        FulfilmentId = fulfilmentId;
        Courier = courier;
        TrackingNumber = trackingNumber;
    }

    public static Result<Delivery> Create(Guid fulfilmentId, string courier,
        string? trackingNumber)
    {
        if (fulfilmentId == Guid.Empty)
        {
            return Result<Delivery>.Failure(Errors.Validation("FulfilmentId is required."));
        }

        if (string.IsNullOrWhiteSpace(courier))
        {
            return Result<Delivery>.Failure(Errors.Validation("Courier is required."));
        }

        return Result<Delivery>.Success(new Delivery(fulfilmentId, courier.Trim(),
            string.IsNullOrWhiteSpace(trackingNumber) ? null : trackingNumber.Trim()));
    }

    public Result MarkInTransit()
    {
        if (Status != Created)
        {
            return Result.Failure(Errors.Validation(
                $"Only a CREATED delivery can move in transit (current status: {Status})."));
        }

        Status = InTransit;
        return Result.Success();
    }

    /// <summary>Marks an IN_TRANSIT delivery delivered and stamps the delivery time.</summary>
    public Result MarkDelivered()
    {
        if (Status != InTransit)
        {
            return Result.Failure(Errors.Validation(
                $"Only an IN_TRANSIT delivery can be marked delivered (current status: {Status})."));
        }

        Status = Delivered;
        DeliveredAt = DateTimeOffset.UtcNow;
        return Result.Success();
    }

    public Result MarkFailed()
    {
        if (Status is not (Created or InTransit))
        {
            return Result.Failure(Errors.Validation(
                $"Only a CREATED or IN_TRANSIT delivery can fail (current status: {Status})."));
        }

        Status = Failed;
        return Result.Success();
    }
}
