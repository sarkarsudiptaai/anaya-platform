using Anaya.Pos.Application.Repositories;
using Anaya.Pos.Domain;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;

namespace Anaya.Pos.Application.Consumers;

/// <summary>
/// POS's first consumer (S-E1.8, integration pass §7.3): on ReturnReceived
/// against a POS sale, mark the sale RETURNED and accumulate the returned
/// quantity per sale line (<c>sale_lines.qty_returned</c>). The sale is
/// returned whatever the outcome (restock / exchange / refund / dispose) —
/// receipt is the moment the bill stops being a clean sale.
///
/// SourceType decides ownership: only <c>POS_SALE</c> (Returns'
/// <c>Return.SourcePosSale</c>) is POS's; an <c>ORDER</c> return — or any
/// other source type, which Returns' own constraint should never emit —
/// acks as a no-op (inbox still recorded), because POS marking nothing is
/// correct there and nacking would poison this queue for an event that can
/// never become POS's.
///
/// Repeat-return guard: Returns does not validate a return against the
/// source sale (SourceId is a cross-service reference it never reads), so
/// the cap lives here — cumulative returned quantity per SKU can never
/// exceed what the sale sold. An over-return fails and the worker
/// nacks/requeues: the return document exists in Returns and its stock leg
/// (Inventory L6) may already have posted, so silently acking would hide a
/// real disagreement; the requeue keeps it visible until a person resolves
/// it (DLQ is S-E12.1). The same failure path covers a DRAFT or VOIDED sale
/// (nothing sold / already reversed — a return against either is a data
/// error, not a state to resurrect) and a sale POS cannot find (an offline
/// sale may not have synced yet; retry is the correct first response).
/// Every line is validated before any mutation, so a failure changes
/// nothing and the retry re-attempts cleanly. Duplicate SKUs in the event
/// are aggregated; a SKU sold on several lines (different batch/price) is
/// allocated across those lines in line order until each line's remaining
/// returnable quantity is used up. The receiving store is not checked
/// against the sale's store — cross-store returns are legitimate.
///
/// Idempotent via inbox_events (event id ReturnReceived:{ReturnId}): a
/// redelivery is a no-op and never double-counts returned quantity. Tenant
/// comes from the event (the worker sets the override before resolving
/// this handler, so the tenant query filter reads the right tenant). Inbox
/// row, sale status and line quantities commit in one SaveChanges — the
/// handler owns the transaction, the worker only acks/nacks.
/// </summary>
public sealed class ReturnReceivedHandler
{
    /// <summary>Returns' source type for a POS sale (Return.SourcePosSale).</summary>
    public const string SourcePosSale = "POS_SALE";

    private readonly IInboxStore _inbox;
    private readonly ISaleRepository _sales;
    private readonly ISaleLineRepository _lines;
    private readonly IUnitOfWork _uow;

    public ReturnReceivedHandler(IInboxStore inbox, ISaleRepository sales,
        ISaleLineRepository lines, IUnitOfWork uow)
    {
        _inbox = inbox;
        _sales = sales;
        _lines = lines;
        _uow = uow;
    }

    public async Task<Result> HandleAsync(ReturnReceived evt, CancellationToken ct = default)
    {
        var eventId = $"ReturnReceived:{evt.ReturnId}";
        if (!await _inbox.TryRecordAsync(eventId, evt.TenantId, ct))
        {
            return Result.Success(); // redelivery: already processed
        }

        if (evt.SourceType != SourcePosSale)
        {
            // Not a POS sale (an order return): ack as a no-op, inbox kept.
            await _uow.SaveChangesAsync(ct);
            return Result.Success();
        }

        if (evt.Lines is null || evt.Lines.Count == 0)
        {
            return Result.Failure(Errors.Validation(
                $"ReturnReceived {evt.ReturnNumber} carries no lines; " +
                "cannot mark the sale returned."));
        }

        var sale = await _sales.GetByIdAsync(evt.SourceId, ct);
        if (sale is null)
        {
            return Result.Failure(Errors.NotFound("Sale"));
        }

        if (sale.Status is not (Sale.Completed or Sale.Returned))
        {
            return Result.Failure(Errors.Validation(
                $"ReturnReceived {evt.ReturnNumber} is against sale " +
                $"{sale.InvoiceNumber} in status {sale.Status}; only a " +
                "COMPLETED (or already RETURNED) sale can take a return."));
        }

        var saleLines = await ListAllSaleLinesAsync(sale.Id, ct);

        var returned = evt.Lines
            .GroupBy(l => l.SkuId)
            .Select(g => (SkuId: g.Key, Qty: g.Sum(l => l.QtyReturned),
                AnyNonPositive: g.Any(l => l.QtyReturned <= 0)))
            .ToList();

        // Validate everything before mutating anything.
        foreach (var line in returned)
        {
            if (line.AnyNonPositive || line.Qty <= 0)
            {
                return Result.Failure(Errors.Validation(
                    $"ReturnReceived {evt.ReturnNumber} line for SKU {line.SkuId} " +
                    "has a non-positive returned quantity."));
            }

            var sold = saleLines.Where(l => l.SkuId == line.SkuId).ToList();
            if (sold.Count == 0)
            {
                return Result.Failure(Errors.Validation(
                    $"ReturnReceived {evt.ReturnNumber} returns SKU {line.SkuId}, " +
                    $"which sale {sale.InvoiceNumber} never sold."));
            }

            var remaining = sold.Sum(l => l.RemainingToReturn);
            if (line.Qty > remaining)
            {
                return Result.Failure(Errors.Validation(
                    $"ReturnReceived {evt.ReturnNumber} returns {line.Qty} of SKU " +
                    $"{line.SkuId} against sale {sale.InvoiceNumber}, but only " +
                    $"{remaining} remains returnable (sold " +
                    $"{sold.Sum(l => l.Qty)}, already returned " +
                    $"{sold.Sum(l => l.QtyReturned)})."));
            }
        }

        foreach (var line in returned)
        {
            var toAllocate = line.Qty;
            foreach (var saleLine in saleLines.Where(l => l.SkuId == line.SkuId))
            {
                if (toAllocate == 0)
                {
                    break;
                }

                var take = Math.Min(toAllocate, saleLine.RemainingToReturn);
                if (take == 0)
                {
                    continue;
                }

                var recorded = saleLine.RecordReturn(take);
                if (recorded.IsFailure)
                {
                    return Result.Failure(recorded.Error!);
                }

                toAllocate -= take;
            }
        }

        var marked = sale.MarkReturned();
        if (marked.IsFailure)
        {
            return Result.Failure(marked.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result.Success();
    }

    /// <summary>
    /// Every line of the sale, paging past the repository's 100-row cap so a
    /// long bill's later lines are never invisible to the return cap.
    /// ListAsync orders by CreatedAt then Id, so allocation order is stable.
    /// </summary>
    private async Task<List<SaleLine>> ListAllSaleLinesAsync(Guid saleId, CancellationToken ct)
    {
        var all = new List<SaleLine>();
        for (var page = 1; ; page++)
        {
            var result = await _lines.ListAsync(l => l.SaleId == saleId,
                new PaginationParams(page, 100), ct);
            all.AddRange(result.Items);
            if (all.Count >= result.Total || result.Items.Count == 0)
            {
                return all;
            }
        }
    }
}
