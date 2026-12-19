using Anaya.Inventory.Application.Repositories;
using Anaya.Inventory.Application.Services;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;

namespace Anaya.Inventory.Application.Consumers;

/// <summary>
/// L1 — consumer of PosSaleCompleted: posts the sale out of stock directly,
/// one ledger OUT row per line (document type POS, document id SaleId,
/// document number the invoice number, batch carried from the line).
/// POS creates no reservation (verified 2026-12-12), so there is no hold to
/// consume — direct posting is the adopted shape (integration pass §5 L1
/// option (i), 2026-12-19). Stock reserved for another channel is never
/// taken: the posting only issues uncommitted stock, so a sale that would
/// break a reservation fails and the worker nacks/requeues rather than
/// silently diverging the till from the ledger.
///
/// Idempotent via inbox_events (event id PosSaleCompleted:{SaleId}): a
/// redelivery is a no-op. Tenant and store come from the event. No Inventory
/// outbox event is emitted: the stock-out mirrors POS's own event, which is
/// already on the bus. All lines are validated before any posting, so a
/// failure mutates nothing and the retry re-attempts cleanly.
/// </summary>
public sealed class PosSaleCompletedHandler
{
    private readonly IInboxStore _inbox;
    private readonly IStockBalanceRepository _balances;
    private readonly StockPostingService _posting;
    private readonly IUnitOfWork _uow;

    public PosSaleCompletedHandler(IInboxStore inbox, IStockBalanceRepository balances,
        StockPostingService posting, IUnitOfWork uow)
    {
        _inbox = inbox;
        _balances = balances;
        _posting = posting;
        _uow = uow;
    }

    public async Task<Result> HandleAsync(PosSaleCompleted evt, CancellationToken ct = default)
    {
        var eventId = $"PosSaleCompleted:{evt.SaleId}";
        if (!await _inbox.TryRecordAsync(eventId, evt.TenantId, ct))
        {
            return Result.Success(); // redelivery: already processed
        }

        if (evt.StoreId == Guid.Empty)
        {
            return Result.Failure(Errors.Validation(
                "PosSaleCompleted carries no StoreId; cannot post stock out."));
        }

        // Validate every line (aggregated per SKU) before posting any, so a
        // short line cannot leave a half-posted sale behind.
        foreach (var group in evt.Lines.GroupBy(l => l.SkuId))
        {
            var qty = group.Sum(l => l.Qty);
            if (group.Any(l => l.Qty <= 0))
            {
                return Result.Failure(Errors.Validation(
                    $"PosSaleCompleted line for SKU {group.Key} has a non-positive quantity."));
            }

            var balance = await _balances.GetBySkuStoreForTenantAsync(
                evt.TenantId, group.Key, evt.StoreId, ct);
            var available = balance?.Available() ?? 0m;
            if (qty > available)
            {
                return Result.Failure(Errors.Validation(
                    $"Cannot post POS sale {evt.InvoiceNumber} out: SKU {group.Key} needs " +
                    $"{qty} but only {available} is available at store {evt.StoreId}."));
            }
        }

        foreach (var line in evt.Lines)
        {
            var row = await _posting.PostOutAsync(line.SkuId, evt.StoreId, "POS",
                evt.SaleId, evt.InvoiceNumber, line.Qty, null, line.BatchId, null, ct,
                evt.TenantId);
            if (row.IsFailure)
            {
                return Result.Failure(row.Error!);
            }
        }

        await _uow.SaveChangesAsync(ct);
        return Result.Success();
    }
}
