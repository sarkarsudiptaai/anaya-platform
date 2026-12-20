namespace Anaya.Reporting.Application.Services;

/// <summary>
/// The full coverage map of the D8 catalog (52 KPIs): which consumer feeds
/// each KPI and how, and which KPIs are not fed in this build and why.
/// Nothing is silently dropped — every KPI has a line here. The §3
/// out-of-scope KPIs of REPORTING_DESIGN_SPEC.md are the "OUT OF SCOPE"
/// lines; the remaining "NOT FED" lines are KPIs no first-build consumer
/// row feeds and no out-of-scope rule names (their inputs live in masters
/// or events this build does not consume). When a new consumer lands, its
/// line moves to FED here first — the map is the checklist, not an
/// afterthought.
/// </summary>
public static class KpiCoverage
{
    /// <summary>One line per KPI: "FED — …", "RECORDED — …", "OUT OF SCOPE — …" or "NOT FED — …".</summary>
    public static IReadOnlyDictionary<string, string> Notes { get; } = new Dictionary<string, string>
    {
        ["K01"] = "FED — PosSaleCompleted ADDITIVE netSales (billed grand total; per-line amounts are not in the event), reversed by PosSaleVoided.",
        ["K02"] = "FED — PosSaleCompleted ADDITIVE netSales per store-day, reversed by PosSaleVoided.",
        ["K03"] = "FED (Slice 13) — store open/close dates added to Identity store master; comparable-store netSales vs priorNetSales components compute LFL %. Stores without open dates are excluded and named, never assumed comparable.",
        ["K04"] = "FED (partial) — PosSaleCompleted ADDITIVE netSales per store-day; the per-category split is NOT FED (the category of a SKU is not in the sale event), so the mix % is derived in the report snapshot from K01 only where the category split exists.",
        ["K05"] = "FED (partial) — PosSaleCompleted ADDITIVE unitsSold per SKU/store/week; the money ranking is NOT FED (no per-line amounts in the sale event).",
        ["K06"] = "FED (Slice 13) — InventoryCogsPosted (Slice 8 WAC snapshots) feeds cogs component; margin % = (netSales−cogs)/netSales. Unknown-cost snapshots (CostKnown=false) are excluded and counted, never silent-zero.",
        ["K07"] = "RECORDED — JournalEntryPosted records totalDebit/totalCredit per month; the value stays null (direct store costs and allocated costs are not in the event).",
        ["K08"] = "FED — PosSaleCompleted ADDITIVE netSales + billCount per store-day; value = netSales ÷ billCount. The tax-inclusive variant is the billed grand total and must be labelled as such.",
        ["K09"] = "FED — PosSaleCompleted ADDITIVE unitsSold + billCount per store-day; value = unitsSold ÷ billCount. Reversed by PosSaleVoided.",
        ["K10"] = "FED (Slice 13) — selling area added to Identity store master; sales/sq ft computes where area is maintained; stores without area stay null with reason.",
        ["K11"] = "RECORDED — InventoryStockReceived records qtyReceived per SKU/store/month; the ageing value stays null (no unit cost in the event — the spec's 'needs unit cost from the event' does not hold: the event carries none — and no receipt-date bucket is in the event).",
        ["K12"] = "FED (Slice 13) — cogs + avgInventoryValue (valuation snapshots, Slice 8) compute turnover where both components exist.",
        ["K13"] = "RECORDED — InventoryStockReceived records qtyReceived per SKU/store/day plus avgDailyQtySold read from this service's own K09 history (trailing 28 days); the days-of-cover value stays null (the on-hand qty is not in the event — the Inventory service owns the balance; a stock-balance snapshot event would feed onHandQty).",
        ["K14"] = "NOT FED — needs units received per SKU/season cohort; the GRN event carries accepted qty but no cohort or season.",
        ["K15"] = "RECORDED — InventoryStockReceived records qtyReceived per SKU/store/day; the availability % stays null (the count of active SKU-locations checked comes from the master data, and the available qty itself is not in the event).",
        ["K16"] = "NOT FED — needs demand history per SKU-location-day; no first-build event carries demand.",
        ["K17"] = "RECORDED — InventoryStockAdjusted records varianceQty (|QtyDelta|) and adjustmentCount per store/day; the value stays null (Σ ledger qty counted is not in the event).",
        ["K18"] = "RECORDED — GoodsReceived records qtySupplied per store/week; the fill % stays null (qty requisitioned is not in the GRN event).",
        ["K19"] = "NOT FED — needs zero-sales windows per SKU plus stock value; the valuation input does not exist yet.",
        ["K20"] = "RECORDED — InventoryStockAdjusted records shortageQty (|QtyDelta| on negative deltas) per store/day; the value stays null (needs the shortage value and Net Sales for the count period).",
        ["K21"] = "NOT FED — needs PO due dates and confirmed dates; no first-build event carries them.",
        ["K22"] = "RECORDED — GoodsReceived records qtyAccepted per SKU/month; the fill % stays null (PO qty is not in the GRN event) and the supplier dimension is not fed (no supplier id in the GRN event).",
        ["K23"] = "RECORDED — GoodsReceived records receiptCount per month; the lead time stays null (the PO confirmation date is not in the GRN event) and the supplier dimension is not fed (no supplier id in the GRN event).",
        ["K24"] = "FED — InvoiceMatched/InvoiceMismatch ADDITIVE priceVariance (the event's VarianceAmount) per month; value = priceVariance. The supplier dimension is not fed (no supplier id in the invoice events).",
        ["K25"] = "FED (Slice 13) — weighted composite with published weights (must sum 100); components shown beside score.",
        ["K26"] = "FED — InvoiceMatched/InvoiceMismatch ADDITIVE matchedCount/mismatchCount per week; value = mismatch ÷ processed × 100. The supplier dimension is not fed (no supplier id in the invoice events).",
        ["K27"] = "NOT FED — the sale event carries no discount amounts, so no discount component exists to record.",
        ["K28"] = "FED (partial, Slice 13) — promo vs baseline sales components compute uplift %; incremental-margin effectiveness needs promo cost component, named missing until fed.",
        ["K29"] = "FED (partial, Slice 13) — markdown/original value components compute markdown %; recovery needs sell-through cohort component.",
        ["K30"] = "FED (Slice 13) — override bills from POS audit/Exceptions detection feed overrideBills/billCount.",
        ["K31"] = "RECORDED — ReturnReceived records unitsReturned per SKU/store/week; the return value stays null (no prices in the return event).",
        ["K32"] = "RECORDED — ReturnReceived records per-condition return counts; the reason mix stays null (no reason code in the return event).",
        ["K33"] = "RECORDED — ReturnRefunded records refundedAmount per store/day; the pending ageing stays null (pending refund state is not in the events).",
        ["K34"] = "NOT FED — needs supplier-return and debit-note documents; no first-build event carries them.",
        ["K35"] = "NOT FED — needs logged till hours; no first-build event carries them.",
        ["K36"] = "NOT FED — the sale event carries no tender breakdown, so no payment-mix component exists to record.",
        ["K37"] = "FED (partial, Slice 13) — unexplained recon difference component from settlement/Exceptions cases; classified fee/chargeback split remains Finance-owned.",
        ["K38"] = "RECORDED — PosDaySessionClosed records countedCash, expectedCash and variance per store/day; the rate stays null (cash sales are not in the close event).",
        ["K39"] = "RECORDED — JournalEntryPosted records totalDebit/totalCredit per month; the value stays null (COGS and store costs are not computed here).",
        ["K40"] = "RECORDED — PosDaySessionClosed records closedSessions per store/day; the exception flag is NOT FED (no exception flag in the close event).",
        ["K41"] = "NOT FED — needs customer purchase history across periods; no first-build event carries it.",
        ["K42"] = "NOT FED — the sale event carries no customer id, so identified sales cannot be attributed.",
        ["K43"] = "RECORDED — LoyaltyPointsEarned/Redeemed/Adjusted record activeMembers (distinct customers with activity in the month, via SeenKeys); the enrolment/active % stays null (total members come from LoyaltyAccountCreated, which no first-build consumer reads).",
        ["K44"] = "RECORDED — LoyaltyPointsEarned/Redeemed/Adjusted record pointsEarned/pointsRedeemed/pointsAdjusted per month; the liability value stays null (Σ outstanding points × value per point; the value per point is a policy input, not in the events).",
        ["K45"] = "NOT FED — needs gross margin per customer cohort; the COGS/valuation input does not exist yet.",
        ["K46"] = "FED (Slice 13) — CouponsIssued/CouponRedeemed (Slice 10) feed redemption %; response % needs targeted-customer denominator, named missing.",
        ["K47"] = "FED — PosSaleCompleted records actualQty per SKU/store/month (the actuals input); ForecastEvaluated records WAPE and Bias as stated; value = WAPE.",
        ["K48"] = "NOT FED — needs the forecast/budget input; Planning's ForecastRecorded is not a first-build consumer event.",
        ["K49"] = "RECORDED — OrderConfirmed/OrderFulfilmentDispatched/OrderDelivered record ordersConfirmed/ordersDispatched/ordersDelivered per day; OTIF % and Cancellation % stay null (promise dates are not in the events, and OrderCancelled is not a first-build consumer event).",
        ["K50"] = "FED (Slice 13) — GstLedgerEntryRecorded (Slice 12) feeds output/input tax; net position summary, not a filing.",
        ["K51"] = "FED (Slice 13) — ExceptionCaseOpened/Resolved/Closed + SLA (Slice 13) feed open value/ageing/breach %.",
        ["K52"] = "FED (Slice 13) — grossMargin + avgInventoryValue compute GMROI where valuation components exist.",
    };
}
