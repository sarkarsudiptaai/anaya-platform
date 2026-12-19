using Anaya.Shared.Kernel;

namespace Anaya.Pos.Domain;

/// <summary>
/// One SKU on one sale, with the price as charged. Tax is derived, not typed:
/// TaxAmount is the tax on the discounted line value at TaxRate, rounded to
/// two decimals (half away from zero), and LineTotal is the discounted value
/// plus tax. A line is never edited — it is removed and re-added.
/// <c>QtyReturned</c> accumulates what Returns has received back against
/// this line (the ReturnReceived consumer); it can never exceed <c>Qty</c>,
/// so the same bill cannot be returned twice beyond what was sold.
/// </summary>
public sealed class SaleLine : IAuditable
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid SaleId { get; private set; }
    /// <summary>References catalog.skus; no FK across services.</summary>
    public Guid SkuId { get; private set; }
    public decimal Qty { get; private set; }
    /// <summary>Quantity received back through Returns so far; never above Qty.</summary>
    public decimal QtyReturned { get; private set; }
    public decimal UnitPrice { get; private set; }
    public decimal Discount { get; private set; }
    public decimal TaxRate { get; private set; }
    public decimal TaxAmount { get; private set; }
    public decimal LineTotal { get; private set; }
    /// <summary>References inventory.batches; no FK across services. Null = not batch-tracked.</summary>
    public Guid? BatchId { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // EF Core.
    private SaleLine()
    {
    }

    private SaleLine(Guid saleId, Guid skuId, decimal qty, decimal unitPrice,
        decimal discount, decimal taxRate, decimal taxAmount, decimal lineTotal,
        Guid? batchId)
    {
        Id = Guid.NewGuid();
        SaleId = saleId;
        SkuId = skuId;
        Qty = qty;
        UnitPrice = unitPrice;
        Discount = discount;
        TaxRate = taxRate;
        TaxAmount = taxAmount;
        LineTotal = lineTotal;
        BatchId = batchId;
    }

    public static Result<SaleLine> Create(Guid saleId, Guid skuId, decimal qty,
        decimal unitPrice, decimal discount, decimal taxRate, Guid? batchId)
    {
        if (saleId == Guid.Empty)
        {
            return Result<SaleLine>.Failure(Errors.Validation("SaleId is required."));
        }

        if (skuId == Guid.Empty)
        {
            return Result<SaleLine>.Failure(Errors.Validation("SkuId is required."));
        }

        if (qty <= 0)
        {
            return Result<SaleLine>.Failure(Errors.Validation(
                "Qty must be greater than zero."));
        }

        if (unitPrice < 0)
        {
            return Result<SaleLine>.Failure(Errors.Validation(
                "UnitPrice cannot be negative."));
        }

        if (discount < 0)
        {
            return Result<SaleLine>.Failure(Errors.Validation(
                "Discount cannot be negative."));
        }

        if (discount > qty * unitPrice)
        {
            return Result<SaleLine>.Failure(Errors.Validation(
                "Discount cannot exceed the line value."));
        }

        if (taxRate < 0)
        {
            return Result<SaleLine>.Failure(Errors.Validation(
                "TaxRate cannot be negative."));
        }

        if (batchId.HasValue && batchId.Value == Guid.Empty)
        {
            return Result<SaleLine>.Failure(Errors.Validation(
                "BatchId must not be empty when given."));
        }

        var discounted = qty * unitPrice - discount;
        var taxAmount = Math.Round(discounted * taxRate / 100m, 2, MidpointRounding.AwayFromZero);
        var lineTotal = discounted + taxAmount;
        return Result<SaleLine>.Success(new SaleLine(saleId, skuId, qty, unitPrice, discount,
            taxRate, taxAmount, lineTotal, batchId));
    }

    /// <summary>Quantity still returnable against this line.</summary>
    public decimal RemainingToReturn => Qty - QtyReturned;

    /// <summary>
    /// Records goods received back against this line. Fails when the
    /// cumulative returned quantity would exceed what was sold — the
    /// repeat-return guard. Returns itself does not check against the
    /// source sale (cross-service), so this cap, enforced by the POS
    /// consumer, is the backstop that blocks an over-return.
    /// </summary>
    public Result RecordReturn(decimal qty)
    {
        if (qty <= 0)
        {
            return Result.Failure(Errors.Validation(
                "Returned qty must be greater than zero."));
        }

        if (QtyReturned + qty > Qty)
        {
            return Result.Failure(Errors.Validation(
                $"Cannot return {qty} against a line that sold {Qty} " +
                $"with {QtyReturned} already returned."));
        }

        QtyReturned += qty;
        return Result.Success();
    }
}
