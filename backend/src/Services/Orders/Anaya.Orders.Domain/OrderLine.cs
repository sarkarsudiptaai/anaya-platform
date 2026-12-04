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
        decimal unitPrice)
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

        return Result<OrderLine>.Success(new OrderLine(orderId, skuId, qtyOrdered, unitPrice));
    }

    /// <summary>Marks the whole ordered quantity allocated (full allocation).</summary>
    public Result AllocateAll()
    {
        if (QtyAllocated > 0)
        {
            return Result.Failure(Errors.Validation(
                "This line is already allocated."));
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
