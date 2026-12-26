using Anaya.Shared.Kernel;

namespace Anaya.Orders.Domain;

/// <summary>
/// One customer order across any channel (states O-1–O-10, R3). Lifecycle:
/// DRAFT → CONFIRMED → ALLOCATED → PICKED → PACKED → DISPATCHED → DELIVERED
/// → CLOSED, CANCELLED from DRAFT/CONFIRMED/ALLOCATED. Once picking has
/// started, a cancellation goes through Returns, not here. TotalAmount is
/// derived from the lines, never typed: it starts at 0 and is re-derived
/// whenever a line is added or removed. A confirmed order reserves stock
/// through Inventory's API (this service owns no stock); fulfilment consumes
/// the reservation through Inventory's API the same way — both are API calls
/// the handlers make, not events. A B2B order (B2bCustomerId set) cannot be
/// confirmed without an APPROVED credit check, and confirmation reserves the
/// order total against the customer's credit limit.
/// </summary>
public sealed class Order : IAuditable
{
    public const string Draft = "DRAFT";
    public const string Confirmed = "CONFIRMED";
    public const string Allocated = "ALLOCATED";
    public const string Picked = "PICKED";
    public const string Packed = "PACKED";
    public const string Dispatched = "DISPATCHED";
    public const string Delivered = "DELIVERED";
    public const string Closed = "CLOSED";
    public const string Cancelled = "CANCELLED";
    // Slice 9 (E7): derived when some, not all, dispatched qty is delivered.
    public const string PartiallyDelivered = "PARTIALLY_DELIVERED";
    public const string PartiallyAllocated = "PARTIALLY_ALLOCATED";

    // Fulfilment types / payment modes / sourcing node (Slice 9, S-E7.1).
    public const string Standard = "STANDARD";
    public const string HomeDelivery = "HOME_DELIVERY";
    public const string StorePickup = "STORE_PICKUP";
    public const string Prepaid = "PREPAID";
    public const string Cod = "COD";
    public const string Credit = "CREDIT";
    public const string SourceStore = "STORE";
    public const string SourceWarehouse = "WAREHOUSE";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public string OrderNumber { get; private set; } = string.Empty;
    /// <summary>References channels; in-service FK.</summary>
    public Guid ChannelId { get; private set; }
    /// <summary>References b2b_customers; in-service FK. Null = retail/OMS order.</summary>
    public Guid? B2bCustomerId { get; private set; }
    /// <summary>References customer.customers; no FK across services. Null = B2B order.</summary>
    public Guid? CustomerId { get; private set; }
    /// <summary>References identity.stores; no FK across services.</summary>
    public Guid? StoreId { get; private set; }
    public string Status { get; private set; } = Draft;
    public DateOnly OrderDate { get; private set; }
    public decimal TotalAmount { get; private set; }
    public string IdempotencyKey { get; private set; } = string.Empty;
    // Slice 9 home-delivery / billing fields (S-E7.1/S-E7.10). Address is
    // captured on the order itself — the customer identity key (D-3) is NOT
    // assumed, so no customer-address master is invented here.
    public string FulfilmentType { get; private set; } = Standard;
    public string PaymentMode { get; private set; } = Prepaid;
    public string? SourceType { get; private set; }
    public string? DeliveryName { get; private set; }
    public string? DeliveryPhone { get; private set; }
    public string? DeliveryAddress { get; private set; }
    public string? DeliveryCity { get; private set; }
    public string? DeliveryPincode { get; private set; }
    public decimal? DeliveryLatitude { get; private set; }
    public decimal? DeliveryLongitude { get; private set; }
    public Guid? DeliverySlotId { get; private set; }
    public decimal DeliveryCharge { get; private set; }
    public decimal CodFee { get; private set; }
    // Slice A storefront loyalty: points redeemed + rupee discount applied
    // to TotalAmount (COD collects the reduced total).
    public int LoyaltyPointsRedeemed { get; private set; }
    public decimal LoyaltyDiscount { get; private set; }
    public DateOnly? PromiseDate { get; private set; }
    public string? CancelReason { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // EF Core.
    private Order()
    {
    }

    private Order(string orderNumber, Guid channelId, Guid? b2bCustomerId, Guid? customerId,
        Guid? storeId, DateOnly orderDate, string idempotencyKey, Guid? id = null)
    {
        Id = id ?? Guid.NewGuid();
        OrderNumber = orderNumber;
        ChannelId = channelId;
        B2bCustomerId = b2bCustomerId;
        CustomerId = customerId;
        StoreId = storeId;
        OrderDate = orderDate;
        IdempotencyKey = idempotencyKey;
    }

    public static Result<Order> Create(string orderNumber, Guid channelId,
        Guid? b2bCustomerId, Guid? customerId, Guid? storeId, DateOnly orderDate,
        string idempotencyKey, Guid? id = null)
    {
        if (string.IsNullOrWhiteSpace(orderNumber))
        {
            return Result<Order>.Failure(Errors.Validation("OrderNumber is required."));
        }

        if (channelId == Guid.Empty)
        {
            return Result<Order>.Failure(Errors.Validation("ChannelId is required."));
        }

        if (b2bCustomerId.HasValue && b2bCustomerId.Value == Guid.Empty)
        {
            return Result<Order>.Failure(Errors.Validation(
                "B2bCustomerId must not be empty when given."));
        }

        if (customerId.HasValue && customerId.Value == Guid.Empty)
        {
            return Result<Order>.Failure(Errors.Validation(
                "CustomerId must not be empty when given."));
        }

        if (storeId.HasValue && storeId.Value == Guid.Empty)
        {
            return Result<Order>.Failure(Errors.Validation(
                "StoreId must not be empty when given."));
        }

        if (orderDate == default)
        {
            return Result<Order>.Failure(Errors.Validation("OrderDate is required."));
        }

        if (string.IsNullOrWhiteSpace(idempotencyKey))
        {
            return Result<Order>.Failure(Errors.Validation("IdempotencyKey is required."));
        }

        return Result<Order>.Success(new Order(orderNumber.Trim(), channelId, b2bCustomerId,
            customerId, storeId, orderDate, idempotencyKey.Trim(), id));
    }

    /// <summary>
    /// Re-derives the order total from its lines. Only a DRAFT order's lines
    /// can change, so only a DRAFT order can be re-derived.
    /// </summary>
    public Result Recalculate(IReadOnlyList<OrderLine> lines)
    {
        if (Status != Draft)
        {
            return Result.Failure(Errors.Validation(
                $"Only a DRAFT order's total can be recalculated (current status: {Status})."));
        }

        // Derived, never typed: goods + delivery + COD fee − loyalty
        // discount (S-E7.10 + Slice A), never below zero.
        TotalAmount = Math.Max(0m, lines.Sum(l => l.LineTotal)
            + DeliveryCharge + CodFee - LoyaltyDiscount);
        return Result.Success();
    }

    /// <summary>Slice A: record loyalty redemption on a DRAFT order
    /// before Recalculate/Confirm. Discount is server-computed in
    /// Customer (points × point value), never client-sent.</summary>
    public Result ApplyLoyaltyDiscount(int points, decimal discount)
    {
        if (Status != Draft)
            return Result.Failure(Errors.Validation(
                "Loyalty discount can only apply to a DRAFT order."));
        if (points < 0 || discount < 0 || (points == 0) != (discount == 0m))
            return Result.Failure(Errors.Validation(
                "Loyalty points and discount must both be positive or both zero."));
        LoyaltyPointsRedeemed = points;
        LoyaltyDiscount = discount;
        return Result.Success();
    }

    /// <summary>
    /// Confirms a DRAFT order. The handler checks the credit gate first for
    /// B2B orders and reserves the credit; this method only moves the state.
    /// </summary>
    public Result Confirm()
    {
        if (Status != Draft)
        {
            return Result.Failure(Errors.Validation(
                $"Only a DRAFT order can be confirmed (current status: {Status})."));
        }

        Status = Confirmed;
        return Result.Success();
    }

    /// <summary>
    /// Marks a CONFIRMED order allocated. The handler sets each line's
    /// allocated quantity to the ordered quantity (full allocation); the
    /// stock reservation itself is made through Inventory's API.
    /// </summary>
    public Result Allocate()
    {
        if (Status is not (Confirmed or PartiallyAllocated))
        {
            return Result.Failure(Errors.Validation(
                $"Only a CONFIRMED or PARTIALLY_ALLOCATED order can be allocated (current status: {Status})."));
        }

        Status = Allocated;
        return Result.Success();
    }

    /// <summary>Slice 9 (S-E7.9): some lines allocated, rest backordered.</summary>
    public Result MarkPartiallyAllocated()
    {
        if (Status is not (Confirmed or PartiallyAllocated))
        {
            return Result.Failure(Errors.Validation(
                $"Only a CONFIRMED order can become PARTIALLY_ALLOCATED (current status: {Status})."));
        }

        Status = PartiallyAllocated;
        return Result.Success();
    }

    public Result MarkPickedFromPartial()
    {
        if (Status != PartiallyAllocated)
        {
            return Result.Failure(Errors.Validation(
                $"Only a PARTIALLY_ALLOCATED order can be picked partially (current status: {Status})."));
        }

        Status = Picked;
        return Result.Success();
    }

    public Result MarkPicked()
    {
        if (Status is not (Allocated or PartiallyAllocated))
        {
            return Result.Failure(Errors.Validation(
                $"Only an ALLOCATED or PARTIALLY_ALLOCATED order can be marked picked (current status: {Status})."));
        }

        Status = Picked;
        return Result.Success();
    }

    public Result MarkPacked()
    {
        if (Status != Picked)
        {
            return Result.Failure(Errors.Validation(
                $"Only a PICKED order can be marked packed (current status: {Status})."));
        }

        Status = Packed;
        return Result.Success();
    }

    public Result MarkDispatched()
    {
        if (Status != Packed)
        {
            return Result.Failure(Errors.Validation(
                $"Only a PACKED order can be marked dispatched (current status: {Status})."));
        }

        Status = Dispatched;
        return Result.Success();
    }

    public Result MarkDelivered()
    {
        if (Status is not (Dispatched or PartiallyDelivered))
        {
            return Result.Failure(Errors.Validation(
                $"Only a DISPATCHED or PARTIALLY_DELIVERED order can be marked delivered (current status: {Status})."));
        }

        Status = Delivered;
        return Result.Success();
    }

    /// <summary>Slice 9 (S-E7.5): derived from delivery lines, never typed.</summary>
    public Result MarkPartiallyDelivered()
    {
        if (Status is not (Dispatched or PartiallyDelivered))
        {
            return Result.Failure(Errors.Validation(
                $"Only a DISPATCHED order can become PARTIALLY_DELIVERED (current status: {Status})."));
        }

        Status = PartiallyDelivered;
        return Result.Success();
    }

    public Result Close()
    {
        if (Status is not (Delivered or PartiallyDelivered))
        {
            return Result.Failure(Errors.Validation(
                $"Only a DELIVERED or PARTIALLY_DELIVERED order can be closed (current status: {Status})."));
        }

        Status = Closed;
        return Result.Success();
    }

    /// <summary>
    /// Cancels an order that has not started picking yet. The handler
    /// releases the reserved B2B credit when the order had been confirmed.
    /// </summary>
    public Result Cancel()
    {
        // C7: PARTIALLY_ALLOCATED is still pre-pick, so it cancels here
        // too (storefront customer cancel). The staff CancelOrderCommand
        // keeps its own narrower gate, so staff behaviour is unchanged.
        if (Status is not (Draft or Confirmed or Allocated or PartiallyAllocated))
        {
            return Result.Failure(Errors.Validation(
                $"Only a DRAFT, CONFIRMED, ALLOCATED or PARTIALLY_ALLOCATED " +
                $"order can be cancelled (current status: {Status})."));
        }

        Status = Cancelled;
        return Result.Success();
    }

    /// <summary>
    /// Slice 9 (S-E7.9) cancel-after-pick: PICKED/PACKED orders cancel only
    /// through this supervised path (handler enforces approver != actor and
    /// a reason; reservation release rides OrderCancelled wasConfirmed).
    /// </summary>
    public Result CancelAfterPick(string reason)
    {
        if (Status is not (Picked or Packed))
        {
            return Result.Failure(Errors.Validation(
                $"Cancel-after-pick applies only to PICKED or PACKED orders (current status: {Status})."));
        }

        if (string.IsNullOrWhiteSpace(reason))
        {
            return Result.Failure(Errors.Validation("A cancel reason is required."));
        }

        CancelReason = reason.Trim();
        Status = Cancelled;
        return Result.Success();
    }

    /// <summary>
    /// Slice 9 (S-E7.1/S-E7.10): home-delivery details + derived charges,
    /// settable while DRAFT. Handler validates serviceability/slot and
    /// computes charge/COD fee from the charge rule — amounts are derived
    /// there, never typed by the caller into TotalAmount.
    /// </summary>
    public Result SetDeliveryDetails(string fulfilmentType, string paymentMode,
        string? sourceType, string? name, string? phone, string? address,
        string? city, string? pincode, decimal? latitude, decimal? longitude,
        Guid? slotId, decimal deliveryCharge, decimal codFee, DateOnly? promiseDate)
    {
        if (Status != Draft)
        {
            return Result.Failure(Errors.Validation(
                $"Delivery details can only change on a DRAFT order (current status: {Status})."));
        }

        if (fulfilmentType is not (Standard or HomeDelivery or StorePickup))
        {
            return Result.Failure(Errors.Validation($"Unknown fulfilment type '{fulfilmentType}'."));
        }

        if (paymentMode is not (Prepaid or Cod or Credit))
        {
            return Result.Failure(Errors.Validation($"Unknown payment mode '{paymentMode}'."));
        }

        if (sourceType is not (null or SourceStore or SourceWarehouse))
        {
            return Result.Failure(Errors.Validation($"Unknown source type '{sourceType}'."));
        }

        if (deliveryCharge < 0 || codFee < 0)
        {
            return Result.Failure(Errors.Validation("Delivery charge and COD fee cannot be negative."));
        }

        if (fulfilmentType == HomeDelivery
            && (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(phone)
                || string.IsNullOrWhiteSpace(address) || string.IsNullOrWhiteSpace(pincode)
                || slotId is null || slotId == Guid.Empty))
        {
            return Result.Failure(Errors.Validation(
                "Home delivery requires recipient name, phone, address, pincode and a delivery slot."));
        }

        FulfilmentType = fulfilmentType;
        PaymentMode = paymentMode;
        SourceType = sourceType;
        DeliveryName = name?.Trim();
        DeliveryPhone = phone?.Trim();
        DeliveryAddress = address?.Trim();
        DeliveryCity = city?.Trim();
        DeliveryPincode = pincode?.Trim();
        DeliveryLatitude = latitude;
        DeliveryLongitude = longitude;
        DeliverySlotId = slotId;
        DeliveryCharge = deliveryCharge;
        CodFee = codFee;
        PromiseDate = promiseDate;
        return Result.Success();
    }

    public Result SetPromiseDate(DateOnly promiseDate)
    {
        if (Status is Closed or Cancelled)
        {
            return Result.Failure(Errors.Validation(
                $"A {Status} order cannot take a promise date."));
        }

        PromiseDate = promiseDate;
        return Result.Success();
    }
}
