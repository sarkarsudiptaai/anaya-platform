namespace Anaya.Inventory.Application;

/// <summary>
/// One (SKU, store) pair whose balance does not reconcile with the ledger
/// and hold documents Inventory owns. <c>Breaks</c> names every failed
/// check for the pair (see ReconcileStockQuery for the vocabulary);
/// the quantities alongside are the two sides of each check, so a break
/// can be investigated without a second query. QuarantinedQty is reported
/// for context only — open returns live in Returns (5010), so
/// returns↔quarantine is NOT reconciled here and is never faked.
/// </summary>
public sealed record StockReconciliationBreakResponse(
    Guid SkuId, Guid StoreId, bool HasBalance,
    decimal PhysicalQty, decimal LedgerProjectedQty, decimal DiscrepancyQty,
    decimal ReservedQty, decimal ReservationsRemainingQty,
    decimal AllocatedQty, decimal AllocationsApprovedQty,
    decimal QuarantinedQty, decimal AvailableQty,
    decimal UnresolvedAdjustmentQty,
    IReadOnlyList<string> Breaks);

/// <summary>
/// On-demand stock↔ledger reconciliation for the caller's tenant
/// (S-E1.9). <c>CheckedPairs</c> is every (SKU, store) pair seen in
/// balances, ledger, active reservations or approved allocations within
/// the optional store/SKU scope; <c>Breaks</c> holds only the pairs that
/// failed a check — an empty list is a clean reconciliation.
/// </summary>
public sealed record StockReconciliationResponse(
    DateTimeOffset GeneratedAt, Guid? StoreId, Guid? SkuId,
    int CheckedPairs, int BreakCount,
    IReadOnlyList<StockReconciliationBreakResponse> Breaks);
