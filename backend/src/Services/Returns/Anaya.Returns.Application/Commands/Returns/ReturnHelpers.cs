using Anaya.Returns.Application.Repositories;
using Anaya.Returns.Domain;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;

namespace Anaya.Returns.Application.Commands.Returns;

/// <summary>
/// Shared reads for the Returns handlers: loading a return's lines and
/// inspections past the 100-row page size, and the outstanding-refund check
/// that keeps the single-outcome model honest (a return with a PENDING or
/// APPROVED refund cannot take the restock, dispose or exchange outcome
/// while the money is still in flight).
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

    /// <summary>Maps a return's lines to the outbox line record.</summary>
    public static List<ReturnLineItem> ToLineItems(IEnumerable<ReturnLine> lines)
        => lines.Select(l => new ReturnLineItem(l.SkuId, l.QtyReturned, l.QtyRestocked,
            l.QtyDisposed, l.Condition)).ToList();
}
