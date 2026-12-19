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
    // Slice 6 money authority snapshot (S-E2.3/S-E2.4): what the server
    // resolved, from where, and the client claim it replaced.
    public string? HsnCode { get; private set; }
    public decimal TaxableValue { get; private set; }
    public decimal CgstAmount { get; private set; }
    public decimal SgstAmount { get; private set; }
    public decimal IgstAmount { get; private set; }
    public decimal CessAmount { get; private set; }
    public decimal CessRate { get; private set; }
    public bool TaxInclusive { get; private set; }
    public string PriceSource { get; private set; } = "CLIENT";
    public Guid? PriceListId { get; private set; }
    public long? PackVersion { get; private set; }
    public decimal? ClientUnitPrice { get; private set; }
    public string? DiscountReasonCode { get; private set; }
    public string? PromotionCode { get; private set; }
    // S-E2.14 line handling: sell UoM / pack multiplier / serial / expiry.
    public Guid? SellUomId { get; private set; }
    public decimal PackMultiplier { get; private set; } = 1m;
    public string? SerialNumber { get; private set; }
    public DateOnly? ExpiryDate { get; private set; }
    /// <summary>Quantity in base units (pack barcode deducts eaches).</summary>
    public decimal BaseQty => Qty * PackMultiplier;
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
        var line = new SaleLine(saleId, skuId, qty, unitPrice, discount,
            taxRate, taxAmount, lineTotal, batchId)
        { TaxableValue = discounted };
        line.SplitTax(interState: false);
        return Result<SaleLine>.Success(line);
    }

    /// <summary>Server-authoritative line (Slice 6): price + GST rate were
    /// resolved server-side from the effective price list / HSN master in
    /// the master pack. Tax-inclusive prices (Indian MRP retail, the
    /// adopted default) back-calculate the taxable value; exclusive prices
    /// add tax on top. Split: intra-state CGST+SGST halves, inter-state
    /// IGST, cess on taxable value either way. Rounding: total tax first,
    /// CGST is the rounded half, SGST takes the remainder so the split
    /// always sums to TaxAmount.</summary>
    public static Result<SaleLine> CreateAuthoritative(Guid saleId, Guid skuId,
        decimal qty, decimal unitPrice, decimal discount, decimal taxRate,
        Guid? batchId, string? hsnCode, bool taxInclusive, bool interState,
        decimal cessRate, string priceSource, Guid? priceListId,
        long? packVersion, decimal? clientUnitPrice, string? discountReasonCode,
        Guid? sellUomId = null, decimal packMultiplier = 1m,
        string? serialNumber = null, DateOnly? expiryDate = null)
    {
        var created = Create(saleId, skuId, qty, unitPrice, discount, taxRate, batchId);
        if (created.IsFailure) return created;
        if (packMultiplier <= 0)
            return Result<SaleLine>.Failure(Errors.Validation(
                "PackMultiplier must be greater than zero."));
        if (cessRate < 0)
            return Result<SaleLine>.Failure(Errors.Validation(
                "Cess rate cannot be negative."));
        var line = created.Value!;
        var discounted = qty * unitPrice - discount;
        if (taxInclusive)
        {
            line.TaxableValue = taxRate == 0 ? discounted
                : Math.Round(discounted * 100m / (100m + taxRate), 2,
                    MidpointRounding.AwayFromZero);
            line.TaxAmount = discounted - line.TaxableValue;
            line.LineTotal = discounted;
        }
        line.TaxInclusive = taxInclusive;
        line.HsnCode = string.IsNullOrWhiteSpace(hsnCode) ? null : hsnCode.Trim();
        line.PriceSource = string.IsNullOrWhiteSpace(priceSource)
            ? "SERVER_PACK" : priceSource.Trim().ToUpperInvariant();
        line.PriceListId = priceListId;
        line.PackVersion = packVersion;
        line.ClientUnitPrice = clientUnitPrice;
        line.DiscountReasonCode = string.IsNullOrWhiteSpace(discountReasonCode)
            ? null : discountReasonCode.Trim().ToUpperInvariant();
        line.SellUomId = sellUomId;
        line.PackMultiplier = packMultiplier;
        line.SerialNumber = string.IsNullOrWhiteSpace(serialNumber)
            ? null : serialNumber.Trim();
        line.ExpiryDate = expiryDate;
        line.CessRate = cessRate;
        line.CessAmount = Math.Round(line.TaxableValue * cessRate / 100m, 2,
            MidpointRounding.AwayFromZero);
        if (line.CessAmount > 0)
        {
            // Cess is charged over and above the inclusive price (it is not
            // part of the MRP back-calculation adopted here).
            line.LineTotal += line.CessAmount;
        }
        line.SplitTax(interState);
        return Result<SaleLine>.Success(line);
    }

    private void SplitTax(bool interState)
    {
        if (interState)
        {
            IgstAmount = TaxAmount; CgstAmount = 0; SgstAmount = 0;
        }
        else
        {
            CgstAmount = Math.Round(TaxAmount / 2m, 2, MidpointRounding.AwayFromZero);
            SgstAmount = TaxAmount - CgstAmount;
            IgstAmount = 0;
        }
    }

    /// <summary>Adds a prorated bill-discount / promotion share to this
    /// line and re-derives tax + total under the line's own tax mode
    /// (S-E2.5/S-E2.6). The share can never exceed the remaining value.</summary>
    public Result ApplyAdditionalDiscount(decimal share, string? promotionCode)
    {
        if (share < 0)
            return Result.Failure(Errors.Validation("Discount share cannot be negative."));
        if (Discount + share > Qty * UnitPrice)
            return Result.Failure(Errors.Validation(
                "Discount cannot exceed the line value."));
        Discount += share;
        // Cess follows the new taxable value (recomputed below).
        if (!string.IsNullOrWhiteSpace(promotionCode))
            PromotionCode = promotionCode.Trim().ToUpperInvariant();
        var discounted = Qty * UnitPrice - Discount;
        if (TaxInclusive)
        {
            TaxableValue = TaxRate == 0 ? discounted
                : Math.Round(discounted * 100m / (100m + TaxRate), 2,
                    MidpointRounding.AwayFromZero);
            TaxAmount = discounted - TaxableValue;
            LineTotal = discounted + CessAmount;
        }
        else
        {
            TaxableValue = discounted;
            TaxAmount = Math.Round(discounted * TaxRate / 100m, 2,
                MidpointRounding.AwayFromZero);
            LineTotal = discounted + TaxAmount + CessAmount;
        }
        var cessBefore = CessAmount;
        CessAmount = Math.Round(TaxableValue * CessRate / 100m, 2,
            MidpointRounding.AwayFromZero);
        LineTotal += CessAmount - cessBefore;
        SplitTax(IgstAmount > 0);
        return Result.Success();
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
