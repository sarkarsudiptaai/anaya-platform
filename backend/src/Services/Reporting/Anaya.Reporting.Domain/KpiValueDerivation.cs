namespace Anaya.Reporting.Domain;

/// <summary>
/// Derives a KPI's value from its stored components, using the D8 formula
/// and nothing else. A value is derived only where the components present
/// suffice for the formula; otherwise the value stays null until the
/// missing input arrives — a value is never computed from an invented
/// input (see REPORTING_DESIGN_SPEC.md §2, update modes). The formulas
/// below are D8's (see REPORTING_D8_EXTRACT.md); no formula is invented
/// here. Components are named numbers, e.g. "netSales", "billCount".
/// </summary>
public static class KpiValueDerivation
{
    public static decimal? Derive(string kpiId, IReadOnlyDictionary<string, decimal> c) => kpiId switch
    {
        // Net Sales / Daily Sales / Category Sales: the value IS the
        // net-sales component (K04's mix % is derived in the report
        // snapshot from K01, not stored here).
        "K01" or "K02" or "K04" => Component(c, "netSales"),
        // SKU Sales — Top / Tail: ranked by units sold; the value is the
        // units component (amounts are not in the sale event).
        "K05" => Component(c, "unitsSold"),
        // Average Bill Value = Net Sales ÷ completed bills.
        "K08" => Divide(c, "netSales", "billCount"),
        // Units per Transaction = Σ units sold ÷ completed bills.
        "K09" => Divide(c, "unitsSold", "billCount"),
        // Days of Cover = qty on hand ÷ average daily qty sold.
        "K13" => Divide(c, "onHandQty", "avgDailyQtySold"),
        // Purchase Price Variance = Σ (invoice − PO price) × accepted qty.
        "K24" => Component(c, "priceVariance"),
        // 3-Way Match Exception Rate = mismatched ÷ processed × 100.
        "K26" => Divide(c, "mismatchCount", "processedCount") is { } r ? r * 100m : null,
        // Demand Forecast Accuracy: the value is WAPE as stated by the
        // Planning evaluation (Bias rides along as a component).
        "K47" => Component(c, "wape"),
        // Slice 13 (S-E14.9): named KPIs compute from real components
        // (valuation/GST/Exceptions/campaigns/store master) or stay null.
        _ => KpiComputeEngine.Compute(kpiId, c).Value,
    };

    private static decimal? Component(IReadOnlyDictionary<string, decimal> c, string name) =>
        c.TryGetValue(name, out var value) ? value : null;

    private static decimal? Divide(IReadOnlyDictionary<string, decimal> c, string numerator, string denominator)
    {
        if (!c.TryGetValue(numerator, out var n) || !c.TryGetValue(denominator, out var d) || d == 0)
        {
            return null;
        }

        return n / d;
    }
}
