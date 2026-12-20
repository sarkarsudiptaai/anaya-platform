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
    // Slice 9 (S-E7.3–S-E7.5): out-for-delivery, partial, RTO lifecycle.
    public const string OutForDelivery = "OUT_FOR_DELIVERY";
    public const string PartiallyDelivered = "PARTIALLY_DELIVERED";
    public const string RtoInitiated = "RTO_INITIATED";
    public const string RtoReceived = "RTO_RECEIVED";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    /// <summary>References fulfilments; in-service FK.</summary>
    public Guid FulfilmentId { get; private set; }
    public string Courier { get; private set; } = string.Empty;
    public string? TrackingNumber { get; private set; }
    public string Status { get; private set; } = Created;
    public DateTimeOffset? DeliveredAt { get; private set; }
    // Slice 9: rider assignment, attempts, failure/RTO, POD evidence.
    // Rider is an assignee label (own rider or courier agent); the actor
    // who records POD comes from JWT claims in the handler, never the body.
    public Guid? RiderId { get; private set; }
    public string? RiderName { get; private set; }
    public string? RiderPhone { get; private set; }
    public int AttemptCount { get; private set; }
    public string? FailureReason { get; private set; }
    public DateTimeOffset? NextAttemptAt { get; private set; }
    public string? PodRecipientName { get; private set; }
    public bool PodOtpVerified { get; private set; }
    public string? PodOtpHash { get; private set; }
    public DateTimeOffset? PodOtpExpiresAt { get; private set; }
    public string? PodSignatureRef { get; private set; }
    public string? PodPhotoRef { get; private set; }
    public decimal? PodLatitude { get; private set; }
    public decimal? PodLongitude { get; private set; }
    public DateTimeOffset? PodCapturedAt { get; private set; }
    public Guid? PodCapturedBy { get; private set; }
    public string? PodIdempotencyKey { get; private set; }
    public decimal CodAmountDue { get; private set; }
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

    public Result AssignRider(Guid? riderId, string riderName, string? riderPhone)
    {
        if (Status is Delivered or PartiallyDelivered or RtoReceived)
        {
            return Result.Failure(Errors.Validation(
                $"A {Status} delivery cannot take a rider assignment."));
        }

        if (string.IsNullOrWhiteSpace(riderName))
        {
            return Result.Failure(Errors.Validation("Rider name is required."));
        }

        RiderId = riderId;
        RiderName = riderName.Trim();
        RiderPhone = string.IsNullOrWhiteSpace(riderPhone) ? null : riderPhone.Trim();
        return Result.Success();
    }

    public Result SetCodAmountDue(decimal amount)
    {
        if (amount < 0)
        {
            return Result.Failure(Errors.Validation("COD amount due cannot be negative."));
        }

        CodAmountDue = amount;
        return Result.Success();
    }

    /// <summary>Stores only the OTP hash + expiry; the code itself is never persisted or returned.</summary>
    public Result IssuePodOtp(string otpHash, DateTimeOffset expiresAt)
    {
        if (Status is not (Created or InTransit or OutForDelivery))
        {
            return Result.Failure(Errors.Validation(
                $"POD OTP can only be issued for an active delivery (current status: {Status})."));
        }

        PodOtpHash = otpHash;
        PodOtpExpiresAt = expiresAt;
        PodOtpVerified = false;
        return Result.Success();
    }

    public Result MarkOutForDelivery()
    {
        if (Status is not (Created or InTransit or Failed))
        {
            return Result.Failure(Errors.Validation(
                $"Only a CREATED, IN_TRANSIT or FAILED (reattempt) delivery can go out for delivery (current status: {Status})."));
        }

        Status = OutForDelivery;
        AttemptCount++;
        FailureReason = null;
        NextAttemptAt = null;
        return Result.Success();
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

    /// <summary>
    /// Slice 9 (S-E7.3): delivered requires POD evidence — recipient plus at
    /// least one of verified OTP / signature reference / photo reference.
    /// No vendor is invented: references are opaque strings the caller
    /// stored wherever it keeps images/signatures.
    /// </summary>
    public Result MarkDelivered(string? recipientName, bool otpVerified,
        string? signatureRef, string? photoRef, decimal? latitude, decimal? longitude,
        DateTimeOffset? capturedAt, Guid? capturedBy, string? idempotencyKey,
        bool partial = false)
    {
        if (Status is not (InTransit or OutForDelivery))
        {
            return Result.Failure(Errors.Validation(
                $"Only an IN_TRANSIT or OUT_FOR_DELIVERY delivery can be marked delivered (current status: {Status})."));
        }

        if (string.IsNullOrWhiteSpace(recipientName))
        {
            return Result.Failure(Errors.Validation("POD recipient name is required."));
        }

        if (!otpVerified && string.IsNullOrWhiteSpace(signatureRef)
            && string.IsNullOrWhiteSpace(photoRef))
        {
            return Result.Failure(Errors.Validation(
                "POD evidence required: verified OTP, signature reference or photo reference."));
        }

        Status = partial ? PartiallyDelivered : Delivered;
        DeliveredAt = capturedAt ?? DateTimeOffset.UtcNow;
        PodRecipientName = recipientName.Trim();
        PodOtpVerified = otpVerified;
        PodSignatureRef = string.IsNullOrWhiteSpace(signatureRef) ? null : signatureRef.Trim();
        PodPhotoRef = string.IsNullOrWhiteSpace(photoRef) ? null : photoRef.Trim();
        PodLatitude = latitude;
        PodLongitude = longitude;
        PodCapturedAt = DeliveredAt;
        PodCapturedBy = capturedBy;
        PodIdempotencyKey = string.IsNullOrWhiteSpace(idempotencyKey) ? null : idempotencyKey.Trim();
        return Result.Success();
    }

    /// <summary>Legacy no-POD path is retired in Slice 9; kept failing closed.</summary>
    public Result MarkDelivered() => MarkDelivered(null, false, null, null, null, null, null, null, null);

    public Result MarkFailed(string? reason = null, DateTimeOffset? nextAttemptAt = null)
    {
        if (Status is not (Created or InTransit or OutForDelivery))
        {
            return Result.Failure(Errors.Validation(
                $"Only a CREATED, IN_TRANSIT or OUT_FOR_DELIVERY delivery can fail (current status: {Status})."));
        }

        Status = Failed;
        FailureReason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
        NextAttemptAt = nextAttemptAt;
        return Result.Success();
    }

    public Result InitiateRto(string reason)
    {
        if (Status is not (Failed or PartiallyDelivered))
        {
            return Result.Failure(Errors.Validation(
                $"RTO can only start from a FAILED or PARTIALLY_DELIVERED delivery (current status: {Status})."));
        }

        if (string.IsNullOrWhiteSpace(reason))
        {
            return Result.Failure(Errors.Validation("An RTO reason is required."));
        }

        Status = RtoInitiated;
        FailureReason = reason.Trim();
        return Result.Success();
    }

    public Result MarkRtoReceived()
    {
        if (Status != RtoInitiated)
        {
            return Result.Failure(Errors.Validation(
                $"Only an RTO_INITIATED delivery can be received back (current status: {Status})."));
        }

        Status = RtoReceived;
        return Result.Success();
    }
}
