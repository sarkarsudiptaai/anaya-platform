using Anaya.Inventory.Application.Repositories;
using Anaya.Inventory.Application.Services;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;

namespace Anaya.Inventory.Application.Consumers;

/// <summary>
/// L2 — consumer of PosSaleVoided: posts the voided sale back into stock,
/// one ledger IN row per line (document type POS, document id SaleId,
/// document number the invoice number, batch carried from the line). The
/// mirror of L1: the sale posted out directly with no reservation, so the
/// void posts straight back in (integration pass §5, adopted 2026-12-19).
///
/// Idempotent via inbox_events (event id PosSaleVoided:{SaleId}): a
/// redelivery is a no-op, so a void can never double-restock. Tenant and
/// store come from the event. No Inventory outbox event is emitted: the
/// stock-in mirrors POS's own event, which is already on the bus.
/// </summary>
public sealed class PosSaleVoidedHandler
{
    private readonly IInboxStore _inbox;
    private readonly StockPostingService _posting;
    private readonly IUnitOfWork _uow;

    public PosSaleVoidedHandler(IInboxStore inbox, StockPostingService posting,
        IUnitOfWork uow)
    {
        _inbox = inbox;
        _posting = posting;
        _uow = uow;
    }

    public async Task<Result> HandleAsync(PosSaleVoided evt, CancellationToken ct = default)
    {
        var eventId = $"PosSaleVoided:{evt.SaleId}";
        if (!await _inbox.TryRecordAsync(eventId, evt.TenantId, ct))
        {
            return Result.Success(); // redelivery: already processed
        }

        if (evt.StoreId == Guid.Empty)
        {
            return Result.Failure(Errors.Validation(
                "PosSaleVoided carries no StoreId; cannot post stock back in."));
        }

        if (evt.Lines.Any(l => l.Qty <= 0))
        {
            return Result.Failure(Errors.Validation(
                "PosSaleVoided carries a line with a non-positive quantity."));
        }

        foreach (var line in evt.Lines)
        {
            var row = await _posting.PostInAsync(line.SkuId, evt.StoreId, "POS",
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
