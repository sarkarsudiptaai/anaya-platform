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
        Guid? storeId, DateOnly orderDate, string idempotencyKey)
    {
        Id = Guid.NewGuid();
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
        string idempotencyKey)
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
            customerId, storeId, orderDate, idempotencyKey.Trim()));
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

        TotalAmount = lines.Sum(l => l.LineTotal);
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
        if (Status != Confirmed)
        {
            return Result.Failure(Errors.Validation(
                $"Only a CONFIRMED order can be allocated (current status: {Status})."));
        }

        Status = Allocated;
        return Result.Success();
    }

    public Result MarkPicked()
    {
        if (Status != Allocated)
        {
            return Result.Failure(Errors.Validation(
                $"Only an ALLOCATED order can be marked picked (current status: {Status})."));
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
        if (Status != Dispatched)
        {
            return Result.Failure(Errors.Validation(
                $"Only a DISPATCHED order can be marked delivered (current status: {Status})."));
        }

        Status = Delivered;
        return Result.Success();
    }

    public Result Close()
    {
        if (Status != Delivered)
        {
            return Result.Failure(Errors.Validation(
                $"Only a DELIVERED order can be closed (current status: {Status})."));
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
        if (Status is not (Draft or Confirmed or Allocated))
        {
            return Result.Failure(Errors.Validation(
                $"Only a DRAFT, CONFIRMED or ALLOCATED order can be cancelled " +
                $"(current status: {Status})."));
        }

        Status = Cancelled;
        return Result.Success();
    }
}
