using System.Linq.Expressions;
using Anaya.Procurement.Application.Repositories;
using Anaya.Procurement.Domain;
using Anaya.Shared.Kernel;

namespace Anaya.Procurement.Application.Commands.SupplierReturns;

/// <summary>
/// The cumulative supplier-return cap (integration pass §8 L11, 2026-12-19):
/// the quantities committed against one GRN line/SKU must never exceed what
/// that GRN accepted for the SKU, or Inventory's stock-out on completion
/// would exceed what the GRN leg posted in and fail on negative stock.
///
/// "Committed" means non-DRAFT returns (APPROVED or COMPLETED — the only
/// other statuses; there is no cancelled state). DRAFTs do not count: a
/// draft is not yet a commitment and there is no delete/cancel for one, so
/// counting drafts would let an abandoned draft block a correct return
/// forever. The cap is therefore checked twice — at create (against the
/// already-committed quantity) and again at approve, the transition that
/// commits a draft — so two full-quantity drafts can be created, but only
/// the first can be approved, and once one is approved/completed a second
/// full-quantity create is rejected outright.
///
/// Handler-enforced, like the other quantity caps in this service: two
/// concurrent approvals could both pass before either saves (no database
/// constraint can express a cumulative sum). The backstop is Inventory's
/// negative-stock guard, which nacks the completion event rather than
/// posting stock below zero.
/// </summary>
internal static class SupplierReturnCap
{
    /// <summary>Total quantity the GRN accepted for the SKU (0 when the SKU is not on the GRN).</summary>
    public static async Task<decimal> AcceptedQtyAsync(IGoodsReceiptLineRepository receiptLines,
        Guid grnId, Guid skuId, CancellationToken ct)
    {
        var lines = await ListAllAsync(receiptLines,
            l => l.GrnId == grnId && l.SkuId == skuId, ct);
        return lines.Sum(l => l.QtyAccepted);
    }

    /// <summary>
    /// Quantity already committed (APPROVED + COMPLETED) against the GRN/SKU,
    /// optionally excluding one return — the one being approved, which is
    /// still DRAFT in the database but whose quantity the caller adds itself.
    /// </summary>
    public static async Task<decimal> CommittedQtyAsync(ISupplierReturnRepository returns,
        Guid grnId, Guid skuId, Guid? excludeReturnId, CancellationToken ct)
    {
        var committed = await ListAllAsync(returns,
            r => r.GrnId == grnId && r.SkuId == skuId && r.Status != SupplierReturn.Draft, ct);
        return committed
            .Where(r => excludeReturnId is null || r.Id != excludeReturnId.Value)
            .Sum(r => r.Qty);
    }

    /// <summary>Fails when committing <paramref name="qty"/> more would exceed the accepted quantity.</summary>
    public static Result Check(decimal accepted, decimal committed, decimal qty)
    {
        if (committed + qty > accepted)
        {
            return Result.Failure(Errors.Validation(
                $"Cannot return {qty}: the receipt accepted {accepted} of this SKU " +
                $"and {committed} is already committed to approved/completed returns."));
        }

        return Result.Success();
    }

    // ListAsync pages at 100 rows max (PaginationParams), and a cap sum over
    // a truncated page would silently under-count — page until Total is
    // collected. Ordering is deterministic (CreatedAt, then Id) in both the
    // EF repository and the test fakes, so pages cannot overlap or skip.
    private static async Task<List<T>> ListAllAsync<T>(IRepository<T> repository,
        Expression<Func<T, bool>> predicate, CancellationToken ct) where T : class
    {
        var all = new List<T>();
        var page = 1;
        while (true)
        {
            var result = await repository.ListAsync(predicate,
                new PaginationParams(page, 100), ct);
            all.AddRange(result.Items);
            if (all.Count >= result.Total || result.Items.Count == 0)
            {
                return all;
            }

            page++;
        }
    }
}
