using System.Linq.Expressions;
using Anaya.Inventory.Application.Cqrs;
using Anaya.Inventory.Application.Repositories;
using Anaya.Inventory.Domain;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Inventory.Application.Queries.Reconciliation;

/// <summary>
/// Leg reconciliation (S-E1.9): on-demand proof that the balance
/// projection still tells the same story as the append-only ledger and
/// the hold documents, per (SKU, store) pair in the caller's tenant,
/// optionally scoped to one store and/or SKU. Empty breaks = clean.
///
/// Checks (the <c>Breaks</c> vocabulary):
/// <list type="bullet">
/// <item><c>PHYSICAL_VS_LEDGER</c> — physical qty differs from the ledger
/// projection (IN + TRANSFER_IN − OUT − TRANSFER_OUT + signed
/// adjustments). A seeded break — a ledger row with no balance move, or
/// a balance move with no ledger row — lands here.</item>
/// <item><c>MISSING_BALANCE</c> — ledger/hold rows exist for a pair with
/// no balance row and a non-zero projection or hold.</item>
/// <item><c>RESERVED_VS_RESERVATIONS</c> — reserved bucket differs from
/// the remaining quantity (Qty − QtyConsumed) of ACTIVE reservations.</item>
/// <item><c>ALLOCATED_VS_ALLOCATIONS</c> — allocated bucket differs from
/// the quantity of APPROVED allocations out of the store.</item>
/// <item><c>NEGATIVE_AVAILABLE</c> — physical − reserved − allocated −
/// quarantined below zero (holds exceed what is physically there).</item>
/// <item><c>UNRESOLVED_ADJUSTMENT</c> — an ADJUSTMENT ledger row whose
/// direction cannot be proven from Inventory's own documents (below);
/// the pair is reported, never silently called clean.</item>
/// </list>
///
/// The ADJUSTMENT direction problem, stated plainly: ledger Qty is always
/// positive and <c>PostAdjustmentAsync</c> writes Math.Abs(delta), so an
/// ADJUSTMENT row alone does not say whether stock went up or down. The
/// sign is recovered from the Inventory-owned source document the row
/// points at — <c>StockAdjustment.QtyDelta</c> for document type
/// ADJUSTMENT, the cycle-count lines' counted−system variance for
/// CYCLE_COUNT — and the absolute quantities must agree, otherwise the
/// row is unresolved. A future signed-quantity ledger change would retire
/// this recovery; until then it is exact, not a guess.
///
/// Boundary (what this does NOT reconcile, by ownership): quarantined
/// quantity against open returns (Returns 5010 owns the return document;
/// no cross-service read exists), sales against stock (POS owns the
/// sale), and in-transit transfer gaps (Warehouse owns the transfer; the
/// L12/L13 ledger pair is the trace). Those cycles join when scheduled
/// reconciliation (S-E12.6) lands; this query is the Inventory-owned
/// truth, on demand — Inventory has no scheduler pattern today, so no
/// scheduled job is invented here. Breaks are returned in the response;
/// raising an Exceptions case automatically is deferred (Exceptions has
/// no consumer and Inventory has no cross-service client pattern —
/// inventing either contract here would be scope creep; S-E12.6 owns it).
///
/// Scale note: this pages through the tenant's balances/ledger/holds
/// (100-row repository pages) in memory. Correct for an on-demand check;
/// a set-based SQL projection is the S-E12.6 scheduled-job shape.
/// </summary>
public sealed record ReconcileStockQuery(Guid? StoreId, Guid? SkuId)
    : IQuery<StockReconciliationResponse>;

public sealed class ReconcileStockQueryValidator : AbstractValidator<ReconcileStockQuery>
{
    public ReconcileStockQueryValidator()
    {
        RuleFor(x => x.StoreId).NotEmpty().When(x => x.StoreId.HasValue);
        RuleFor(x => x.SkuId).NotEmpty().When(x => x.SkuId.HasValue);
    }
}

public sealed class ReconcileStockQueryHandler
    : IRequestHandler<ReconcileStockQuery, Result<StockReconciliationResponse>>
{
    public const string PhysicalVsLedger = "PHYSICAL_VS_LEDGER";
    public const string MissingBalance = "MISSING_BALANCE";
    public const string ReservedVsReservations = "RESERVED_VS_RESERVATIONS";
    public const string AllocatedVsAllocations = "ALLOCATED_VS_ALLOCATIONS";
    public const string NegativeAvailable = "NEGATIVE_AVAILABLE";
    public const string UnresolvedAdjustment = "UNRESOLVED_ADJUSTMENT";

    private readonly IStockBalanceRepository _balances;
    private readonly IInventoryLedgerRepository _ledger;
    private readonly IStockReservationRepository _reservations;
    private readonly IStockAllocationRepository _allocations;
    private readonly IStockAdjustmentRepository _adjustments;
    private readonly ICycleCountLineRepository _countLines;

    public ReconcileStockQueryHandler(IStockBalanceRepository balances,
        IInventoryLedgerRepository ledger, IStockReservationRepository reservations,
        IStockAllocationRepository allocations, IStockAdjustmentRepository adjustments,
        ICycleCountLineRepository countLines)
    {
        _balances = balances;
        _ledger = ledger;
        _reservations = reservations;
        _allocations = allocations;
        _adjustments = adjustments;
        _countLines = countLines;
    }

    public async Task<Result<StockReconciliationResponse>> Handle(
        ReconcileStockQuery query, CancellationToken ct)
    {
        var balances = await ListAllAsync(_balances, b =>
            (!query.StoreId.HasValue || b.StoreId == query.StoreId.Value)
            && (!query.SkuId.HasValue || b.SkuId == query.SkuId.Value), ct);
        var ledger = await ListAllAsync(_ledger, l =>
            (!query.StoreId.HasValue || l.StoreId == query.StoreId.Value)
            && (!query.SkuId.HasValue || l.SkuId == query.SkuId.Value), ct);
        var reservations = await ListAllAsync(_reservations, r =>
            r.Status == StockReservation.Active
            && (!query.StoreId.HasValue || r.StoreId == query.StoreId.Value)
            && (!query.SkuId.HasValue || r.SkuId == query.SkuId.Value), ct);
        var allocations = await ListAllAsync(_allocations, a =>
            a.Status == StockAllocation.Approved
            && (!query.StoreId.HasValue || a.FromStoreId == query.StoreId.Value)
            && (!query.SkuId.HasValue || a.SkuId == query.SkuId.Value), ct);

        var pairs = new Dictionary<(Guid SkuId, Guid StoreId), Pair>();
        Pair For(Guid skuId, Guid storeId)
        {
            if (!pairs.TryGetValue((skuId, storeId), out var pair))
            {
                pair = new Pair(skuId, storeId);
                pairs[(skuId, storeId)] = pair;
            }

            return pair;
        }

        foreach (var balance in balances)
        {
            For(balance.SkuId, balance.StoreId).Balance = balance;
        }

        foreach (var row in ledger.Where(r => r.MovementType != InventoryLedger.Adjustment))
        {
            var pair = For(row.SkuId, row.StoreId);
            pair.LedgerProjected += row.MovementType is InventoryLedger.In
                or InventoryLedger.TransferIn
                ? row.Qty
                : -row.Qty;
        }

        await ApplyAdjustmentsAsync(
            ledger.Where(r => r.MovementType == InventoryLedger.Adjustment).ToList(),
            For, ct);

        foreach (var reservation in reservations)
        {
            For(reservation.SkuId, reservation.StoreId).ReservationsRemaining
                += reservation.RemainingQty;
        }

        foreach (var allocation in allocations)
        {
            For(allocation.SkuId, allocation.FromStoreId).AllocationsApproved
                += allocation.Qty;
        }

        var breaks = new List<StockReconciliationBreakResponse>();
        foreach (var pair in pairs.Values
                     .OrderBy(p => p.StoreId).ThenBy(p => p.SkuId))
        {
            var balance = pair.Balance;
            var physical = balance?.PhysicalQty ?? 0m;
            var reserved = balance?.ReservedQty ?? 0m;
            var allocated = balance?.AllocatedQty ?? 0m;
            var quarantined = balance?.QuarantinedQty ?? 0m;
            var available = physical - reserved - allocated - quarantined;
            var failed = new List<string>();

            if (balance is null
                && (pair.LedgerProjected != 0m || pair.ReservationsRemaining != 0m
                    || pair.AllocationsApproved != 0m))
            {
                failed.Add(MissingBalance);
            }

            if (physical != pair.LedgerProjected)
            {
                failed.Add(PhysicalVsLedger);
            }

            if (reserved != pair.ReservationsRemaining)
            {
                failed.Add(ReservedVsReservations);
            }

            if (allocated != pair.AllocationsApproved)
            {
                failed.Add(AllocatedVsAllocations);
            }

            if (available < 0m)
            {
                failed.Add(NegativeAvailable);
            }

            if (pair.UnresolvedAdjustmentQty != 0m)
            {
                failed.Add(UnresolvedAdjustment);
            }

            if (failed.Count == 0)
            {
                continue;
            }

            breaks.Add(new StockReconciliationBreakResponse(
                pair.SkuId, pair.StoreId, balance is not null,
                physical, pair.LedgerProjected, physical - pair.LedgerProjected,
                reserved, pair.ReservationsRemaining,
                allocated, pair.AllocationsApproved,
                quarantined, available,
                pair.UnresolvedAdjustmentQty, failed));
        }

        return Result<StockReconciliationResponse>.Success(
            new StockReconciliationResponse(DateTimeOffset.UtcNow, query.StoreId,
                query.SkuId, pairs.Count, breaks.Count, breaks));
    }

    /// <summary>
    /// Folds ADJUSTMENT ledger rows into the projection with the sign
    /// recovered from the source document (see the query summary). Rows
    /// are grouped by document + SKU + store first: a cycle count posts
    /// one row per line, so several rows can share one document.
    /// </summary>
    private async Task ApplyAdjustmentsAsync(List<InventoryLedger> rows,
        Func<Guid, Guid, Pair> pairFor, CancellationToken ct)
    {
        foreach (var group in rows.GroupBy(r =>
                     (r.DocumentType, r.DocumentId, r.SkuId, r.StoreId)))
        {
            var pair = pairFor(group.Key.SkuId, group.Key.StoreId);
            var ledgerQty = group.Sum(r => r.Qty);
            decimal? signed = null;

            if (group.Key.DocumentType == "ADJUSTMENT")
            {
                var adjustment = await _adjustments.GetByIdAsync(group.Key.DocumentId, ct);
                if (adjustment is not null
                    && adjustment.SkuId == group.Key.SkuId
                    && adjustment.StoreId == group.Key.StoreId
                    && Math.Abs(adjustment.QtyDelta) == ledgerQty)
                {
                    signed = adjustment.QtyDelta;
                }
            }
            else if (group.Key.DocumentType == "CYCLE_COUNT")
            {
                var lines = await ListAllAsync(_countLines, l =>
                    l.CycleCountId == group.Key.DocumentId
                    && l.SkuId == group.Key.SkuId, ct);
                var variances = lines.Select(l => l.CountedQty - l.SystemQty)
                    .Where(v => v != 0m).ToList();
                if (variances.Count > 0
                    && variances.Sum(v => Math.Abs(v)) == ledgerQty)
                {
                    signed = variances.Sum();
                }
            }

            if (signed.HasValue)
            {
                pair.LedgerProjected += signed.Value;
            }
            else
            {
                pair.UnresolvedAdjustmentQty += ledgerQty;
            }
        }
    }

    /// <summary>Pages past the repository's 100-row cap; nothing is silently truncated.</summary>
    private static async Task<List<T>> ListAllAsync<T>(IRepository<T> repository,
        Expression<Func<T, bool>> predicate, CancellationToken ct) where T : class
    {
        var all = new List<T>();
        for (var page = 1; ; page++)
        {
            var result = await repository.ListAsync(predicate,
                new PaginationParams(page, 100), ct);
            all.AddRange(result.Items);
            if (all.Count >= result.Total || result.Items.Count == 0)
            {
                return all;
            }
        }
    }

    private sealed class Pair(Guid skuId, Guid storeId)
    {
        public Guid SkuId { get; } = skuId;
        public Guid StoreId { get; } = storeId;
        public StockBalance? Balance { get; set; }
        public decimal LedgerProjected { get; set; }
        public decimal ReservationsRemaining { get; set; }
        public decimal AllocationsApproved { get; set; }
        public decimal UnresolvedAdjustmentQty { get; set; }
    }
}
