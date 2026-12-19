using Anaya.Returns.Application.Repositories;
using Anaya.Returns.Domain;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;

namespace Anaya.Returns.Application.Commands.Returns;

/// <summary>
/// Shared reads for the Returns handlers: loading a return's lines and
/// inspections past the 100-row page size, the outstanding-refund check
/// that keeps the single-outcome model honest (a return with a PENDING or
/// APPROVED refund cannot take the restock, dispose or exchange outcome
/// while the money is still in flight), and the two guards every outcome
/// shares since 2026-12-19 — every line fully accounted, and a receiving
/// store present (required at receipt; a legacy store-less return cannot
/// take an outcome, because its event could not name the store Inventory
/// must move stock in).
/// </summary>
internal static class ReturnHelpers
{
    public static async Task<List<ReturnLine>> ListAllLinesAsync(
        IReturnLineRepository lines, Guid returnId, CancellationToken ct)
    {
        var all = new List<ReturnLine>();
        var page = 1;
        while (true)
        {
            var batch = await lines.ListAsync(l => l.ReturnId == returnId,
                new PaginationParams(page, 100), ct);
            all.AddRange(batch.Items);
            if (batch.Items.Count < 100)
            {
                break;
            }

            page++;
        }

        return all;
    }

    public static async Task<List<Inspection>> ListAllInspectionsAsync(
        IInspectionRepository inspections, Guid returnId, CancellationToken ct)
    {
        var all = new List<Inspection>();
        var page = 1;
        while (true)
        {
            var batch = await inspections.ListAsync(i => i.ReturnId == returnId,
                new PaginationParams(page, 100), ct);
            all.AddRange(batch.Items);
            if (batch.Items.Count < 100)
            {
                break;
            }

            page++;
        }

        return all;
    }

    public static async Task<List<Refund>> ListAllRefundsAsync(
        IRefundRepository refunds, Guid returnId, CancellationToken ct)
    {
        var all = new List<Refund>();
        var page = 1;
        while (true)
        {
            var batch = await refunds.ListAsync(r => r.ReturnId == returnId,
                new PaginationParams(page, 100), ct);
            all.AddRange(batch.Items);
            if (batch.Items.Count < 100)
            {
                break;
            }

            page++;
        }

        return all;
    }

    /// <summary>A refund is outstanding while it is PENDING or APPROVED.</summary>
    public static Task<bool> HasOutstandingRefundAsync(
        IRefundRepository refunds, Guid returnId, CancellationToken ct)
        => refunds.ExistsAsync(r => r.ReturnId == returnId
            && (r.Status == Refund.Pending || r.Status == Refund.Approved), ct);

    /// <summary>
    /// Every line fully accounted (restocked + disposed = returned), and at
    /// least one line — the guard MarkRestocked has always applied, now
    /// shared by all four outcomes so no outcome event can strand
    /// quarantined goods (integration pass §7, option (i)).
    /// </summary>
    public static bool LinesFullyAccounted(IReadOnlyList<ReturnLine> lines)
        => lines.Count > 0
            && lines.All(l => l.QtyRestocked + l.QtyDisposed == l.QtyReturned);

    /// <summary>
    /// The receiving store for the outcome event, or null for a legacy
    /// return created before the store was required at receipt.
    /// </summary>
    public static Guid? ReceivingStore(Return ret)
        => ret.StoreId is { } storeId && storeId != Guid.Empty ? storeId : null;

    /// <summary>The refund cap: the ReturnedValue snapshot stored on the lines.</summary>
    public static decimal StoredReturnedValue(IEnumerable<ReturnLine> lines)
        => lines.Sum(l => l.ReturnedValue);

    /// <summary>Maps a return's lines to the outbox line record.</summary>
    public static List<ReturnLineItem> ToLineItems(IEnumerable<ReturnLine> lines)
        => lines.Select(l => new ReturnLineItem(l.SkuId, l.QtyReturned, l.QtyRestocked,
            l.QtyDisposed, l.Condition)).ToList();
}
