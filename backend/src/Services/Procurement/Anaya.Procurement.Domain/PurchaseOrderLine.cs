using Anaya.Shared.Kernel;

namespace Anaya.Procurement.Domain;

/// <summary>One line on a purchase order: ordered quantity, received quantity, unit cost. LineTotal is derived.</summary>
public sealed class PurchaseOrderLine : IAuditable
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid PoId { get; private set; }
    /// <summary>References catalog.skus; no FK across services.</summary>
    public Guid SkuId { get; private set; }
    /// <summary>References catalog.uoms; no FK across services.</summary>
    public Guid? UomId { get; private set; }
    public decimal QtyOrdered { get; private set; }
    public decimal QtyReceived { get; private set; }
    public decimal UnitCost { get; private set; }
    public decimal LineTotal { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    public bool IsFullyReceived => QtyReceived >= QtyOrdered;

    // EF Core.
    private PurchaseOrderLine()
    {
    }

    private PurchaseOrderLine(Guid poId, Guid skuId, Guid? uomId, decimal qtyOrdered, decimal unitCost)
    {
        Id = Guid.NewGuid();
        PoId = poId;
        SkuId = skuId;
        UomId = uomId;
        QtyOrdered = qtyOrdered;
        UnitCost = unitCost;
        LineTotal = qtyOrdered * unitCost;
    }

    public static Result<PurchaseOrderLine> Create(Guid poId, Guid skuId, Guid? uomId,
        decimal qtyOrdered, decimal unitCost)
    {
        if (poId == Guid.Empty)
        {
            return Result<PurchaseOrderLine>.Failure(Errors.Validation("PoId is required."));
        }

        if (skuId == Guid.Empty)
        {
            return Result<PurchaseOrderLine>.Failure(Errors.Validation("SkuId is required."));
        }

        if (qtyOrdered <= 0)
        {
            return Result<PurchaseOrderLine>.Failure(Errors.Validation("QtyOrdered must be greater than zero."));
        }

        if (unitCost < 0)
        {
            return Result<PurchaseOrderLine>.Failure(Errors.Validation("UnitCost cannot be negative."));
        }

        return Result<PurchaseOrderLine>.Success(new PurchaseOrderLine(poId, skuId, uomId, qtyOrdered, unitCost));
    }

    /// <summary>
    /// Records accepted stock against this line. The ordered quantity is the
    /// ceiling: over-receipt is rejected. No tolerance policy exists in the
    /// schema (no tolerance column), so v1 enforces the ordered quantity
    /// strictly; tolerances need a business-defined policy first.
    /// </summary>
    public Result Receive(decimal qty)
    {
        if (qty <= 0)
        {
            return Result.Failure(Errors.Validation("Received quantity must be greater than zero."));
        }

        if (QtyReceived + qty > QtyOrdered)
        {
            return Result.Failure(Errors.Validation(
                $"Cannot receive {qty} more: line ordered {QtyOrdered}, already received {QtyReceived}."));
        }

        QtyReceived += qty;
        return Result.Success();
    }
}
