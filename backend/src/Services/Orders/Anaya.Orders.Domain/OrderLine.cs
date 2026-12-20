using Anaya.Shared.Kernel;

namespace Anaya.Orders.Domain;

/// <summary>
/// One SKU on an order. Allocated and fulfilled quantities are tracked
/// separately so a partial fulfilment stays visible: allocation marks the
/// whole ordered quantity allocated, fulfilment moves quantities from
/// allocated to fulfilled as fulfilments are dispatched.
/// </summary>
public sealed class OrderLine : IAuditable
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    /// <summary>References orders; in-service FK.</summary>
    public Guid OrderId { get; private set; }
    /// <summary>References catalog.skus; no FK across services.</summary>
    public Guid SkuId { get; private set; }
    public decimal QtyOrdered { get; private set; }
    public decimal QtyAllocated { get; private set; }
    public decimal QtyFulfilled { get; private set; }
    public decimal UnitPrice { get; private set; }
    public decimal LineTotal { get; private set; }
    // Slice 9: tax snapshot for the order tax invoice (S-E7.2). Null = not
    // captured; invoicing fails closed rather than billing silent 0% GST.
    // An explicit 0 is a real exempt/zero-rated line.
    public decimal? TaxRatePercent { get; private set; }
    public string? HsnCode { get; private set; }
    // Slice 9 (S-E7.5): delivered/refused/damaged split, derived from
    // delivery lines; order status PARTIALLY_DELIVERED derives from these.
    public decimal QtyDelivered { get; private set; }
    public decimal QtyRefused { get; private set; }
    public decimal QtyDamaged { get; private set; }
    public decimal QtyBackordered => QtyOrdered - QtyAllocated;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // EF Core.
    private OrderLine()
    {
    }

    private OrderLine(Guid orderId, Guid skuId, decimal qtyOrdered, decimal unitPrice)
    {
        Id = Guid.NewGuid();
        OrderId = orderId;
        SkuId = skuId;
        QtyOrdered = qtyOrdered;
        UnitPrice = unitPrice;
        LineTotal = qtyOrdered * unitPrice;
    }

    public static Result<OrderLine> Create(Guid orderId, Guid skuId, decimal qtyOrdered,
        decimal unitPrice, decimal? taxRatePercent = null, string? hsnCode = null)
    {
        if (orderId == Guid.Empty)
        {
            return Result<OrderLine>.Failure(Errors.Validation("OrderId is required."));
        }

        if (skuId == Guid.Empty)
        {
            return Result<OrderLine>.Failure(Errors.Validation("SkuId is required."));
        }

        if (qtyOrdered <= 0)
        {
            return Result<OrderLine>.Failure(Errors.Validation(
                "QtyOrdered must be greater than zero."));
        }

        if (unitPrice < 0)
        {
            return Result<OrderLine>.Failure(Errors.Validation(
                "UnitPrice cannot be negative."));
        }

        if (taxRatePercent is < 0 or > 100)
        {
            return Result<OrderLine>.Failure(Errors.Validation(
                "TaxRatePercent must be between 0 and 100 when given."));
        }

        var line = new OrderLine(orderId, skuId, qtyOrdered, unitPrice)
        {
            TaxRatePercent = taxRatePercent,
            HsnCode = string.IsNullOrWhiteSpace(hsnCode) ? null : hsnCode.Trim(),
        };
        return Result<OrderLine>.Success(line);
    }

    /// <summary>
    /// Slice 9 (S-E7.9): allocate a partial quantity; the remainder is the
    /// backorder. Replaces the old full-allocation assertion as the only
    /// path — AllocateAll remains for the legacy full-allocate command.
    /// </summary>
    public Result Allocate(decimal qty)
    {
        if (qty <= 0)
        {
            return Result.Failure(Errors.Validation("Allocated qty must be greater than zero."));
        }

        if (QtyAllocated + qty > QtyOrdered)
        {
            return Result.Failure(Errors.Validation(
                $"Cannot allocate {qty}: only {QtyOrdered - QtyAllocated} of this line remains unallocated."));
        }

        QtyAllocated += qty;
        return Result.Success();
    }

    /// <summary>Slice 9 (S-E7.5): record a delivery-line outcome split.</summary>
    public Result RecordDeliveryOutcome(decimal delivered, decimal refused, decimal damaged)
    {
        if (delivered < 0 || refused < 0 || damaged < 0)
        {
            return Result.Failure(Errors.Validation("Delivery outcome quantities cannot be negative."));
        }

        if (QtyDelivered + QtyRefused + QtyDamaged + delivered + refused + damaged > QtyFulfilled)
        {
            return Result.Failure(Errors.Validation(
                "Delivery outcome exceeds the dispatched quantity for this line."));
        }

        QtyDelivered += delivered;
        QtyRefused += refused;
        QtyDamaged += damaged;
        return Result.Success();
    }

    /// <summary>Marks the whole ordered quantity allocated (full allocation).</summary>
    public Result AllocateAll()
    {
        if (QtyAllocated >= QtyOrdered)
        {
            return Result.Failure(Errors.Validation(
                "This line is already fully allocated."));
        }

        QtyAllocated = QtyOrdered;
        return Result.Success();
    }

    /// <summary>
    /// Moves a quantity from allocated to fulfilled when a fulfilment is
    /// dispatched. Fails when the quantity would exceed what was ordered.
    /// </summary>
    public Result Fulfil(decimal qty)
    {
        if (qty <= 0)
        {
            return Result.Failure(Errors.Validation("Qty must be greater than zero."));
        }

        if (QtyFulfilled + qty > QtyOrdered)
        {
            return Result.Failure(Errors.Validation(
                $"Cannot fulfil {qty}: only {QtyOrdered - QtyFulfilled} of this line " +
                "remains unfulfilled."));
        }

        QtyFulfilled += qty;
        return Result.Success();
    }
}
