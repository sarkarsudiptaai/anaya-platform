namespace Anaya.Shared.Kernel;

/// <summary>
/// Slice 11 single tax determination engine (S-E9.6). Pure and shared by
/// POS, Orders, Procurement, Catalog preview and GST so the same SKU taxes
/// identically in every document type. Rate resolution (HSN/slab,
/// effective dating, tenant override) stays in Catalog data; this engine
/// only computes — and fails closed on an unknown (null) rate: 0% is a
/// rate a master must state explicitly, never an assumption.
///
/// Adopted semantics (reversible, preserving Slice 6 POS behaviour):
/// tax-inclusive (MRP) prices back-calculate taxable value from the GST
/// rate only; cess is charged over and above on the taxable value.
/// Intra-state splits CGST (rounded half) + SGST (remainder) so the split
/// always sums to the tax; inter-state is IGST. Reverse charge computes
/// the tax but does not add it to the document total (recipient pays).
/// Composition scheme charges no tax to the customer (tenant-side flat
/// tax is a Finance/GST filing matter, Slice 12).
/// </summary>
public sealed record TaxInput(
    decimal Amount,
    decimal? GstRate,
    decimal CessRate = 0m,
    bool TaxInclusive = true,
    bool InterState = false,
    bool ReverseCharge = false,
    string Scheme = "REGULAR",
    int RoundingPlaces = 2);

public sealed record TaxResult(
    decimal TaxableValue, decimal TaxAmount, decimal CgstAmount, decimal SgstAmount,
    decimal IgstAmount, decimal CessAmount, decimal Total, bool ReverseCharge, string Explain);

public static class TaxEngine
{
    public static Result<TaxResult> Compute(TaxInput input)
    {
        if (input.Amount < 0)
            return Result<TaxResult>.Failure(Errors.Validation("Taxable amount cannot be negative."));
        if (input.GstRate is null)
            return Result<TaxResult>.Failure(Errors.Validation(
                "GST rate is unknown — tax fails closed, never silent 0%. Fix the HSN/slab master."));
        if (input.GstRate < 0 || input.CessRate < 0)
            return Result<TaxResult>.Failure(Errors.Validation("Tax rates cannot be negative."));
        var scheme = (input.Scheme ?? "REGULAR").Trim().ToUpperInvariant();
        if (scheme is not ("REGULAR" or "COMPOSITION" or "EXEMPT"))
            return Result<TaxResult>.Failure(Errors.Validation("Scheme must be REGULAR, COMPOSITION or EXEMPT."));
        var places = Math.Clamp(input.RoundingPlaces, 0, 4);
        decimal Round(decimal v) => Math.Round(v, places, MidpointRounding.AwayFromZero);

        if (scheme is "COMPOSITION" or "EXEMPT")
        {
            return Result<TaxResult>.Success(new TaxResult(Round(input.Amount), 0, 0, 0, 0, 0,
                Round(input.Amount), false,
                scheme == "COMPOSITION"
                    ? "Composition scheme: no GST charged to customer."
                    : "Exempt supply: no GST charged."));
        }

        var rate = input.GstRate.Value;
        decimal taxable, tax;
        if (input.TaxInclusive)
        {
            taxable = rate == 0 ? Round(input.Amount)
                : Round(input.Amount * 100m / (100m + rate));
            tax = Round(input.Amount) - taxable;
        }
        else
        {
            taxable = Round(input.Amount);
            tax = Round(taxable * rate / 100m);
        }
        var cess = Round(taxable * input.CessRate / 100m);
        decimal cgst = 0, sgst = 0, igst = 0;
        if (input.InterState) igst = tax;
        else { cgst = Round(tax / 2m); sgst = tax - cgst; }
        var total = input.TaxInclusive
            ? Round(input.Amount) + cess
            : taxable + tax + cess;
        if (input.ReverseCharge) total -= tax + cess;
        var explain = $"{(input.TaxInclusive ? "inclusive" : "exclusive")} GST {rate}% " +
            $"on taxable {taxable:0.00} = {tax:0.00} " +
            $"({(input.InterState ? "IGST" : "CGST+SGST")})" +
            (cess > 0 ? $", cess {input.CessRate}% = {cess:0.00}" : "") +
            (input.ReverseCharge ? ", reverse charge (recipient pays)" : "");
        return Result<TaxResult>.Success(new TaxResult(taxable, tax, cgst, sgst, igst,
            cess, total, input.ReverseCharge, explain));
    }

    /// <summary>Place-of-supply determination: equal state codes = intra-state;
    /// different = inter-state; unknown supply state fails closed unless the
    /// caller explicitly defaults (POS walk-in default is intra-state).</summary>
    public static Result<bool> IsInterState(string? sellerStateCode, string? placeOfSupplyStateCode,
        bool defaultIntraWhenUnknown = true)
    {
        if (string.IsNullOrWhiteSpace(sellerStateCode))
            return Result<bool>.Failure(Errors.Validation(
                "Seller state code is not configured — place of supply cannot be determined."));
        if (string.IsNullOrWhiteSpace(placeOfSupplyStateCode))
            return defaultIntraWhenUnknown
                ? Result<bool>.Success(false)
                : Result<bool>.Failure(Errors.Validation("Place of supply is required for this document."));
        return Result<bool>.Success(!string.Equals(sellerStateCode.Trim(),
            placeOfSupplyStateCode.Trim(), StringComparison.OrdinalIgnoreCase));
    }
}
