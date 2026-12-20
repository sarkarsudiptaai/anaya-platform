using Anaya.Inventory.Application.Repositories;
using Anaya.Inventory.Application.Services;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;

namespace Anaya.Inventory.Application.Consumers;

/// <summary>
/// Consumer of ProcurementGoodsReceived: posts each accepted GRN line into
/// stock (ledger IN row + physical stock up) and emits
/// <c>InventoryStockReceived</c> per line, so Finance and the reporting
/// service can follow the receipt. Idempotent via inbox_events: the event id
/// is the GRN id, so a redelivery is a no-op. The store comes from the event.
/// The tenant comes from the event, never from the ambient provider — a
/// background worker has no HTTP request, so the provider would fall back to
/// the configured default tenant and post into the wrong tenant.
/// </summary>
public sealed class ProcurementGoodsReceivedHandler
{
    private readonly IInboxStore _inbox;
    private readonly StockPostingService _posting;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;

    public ProcurementGoodsReceivedHandler(IInboxStore inbox, StockPostingService posting,
        IUnitOfWork uow, IOutboxWriter outbox)
    {
        _inbox = inbox;
        _posting = posting;
        _uow = uow;
        _outbox = outbox;
    }

    public async Task<Result> HandleAsync(ProcurementGoodsReceived evt, CancellationToken ct = default)
    {
        var eventId = $"ProcurementGoodsReceived:{evt.GoodsReceiptId}";
        if (!await _inbox.TryRecordAsync(eventId, evt.TenantId, ct))
        {
            return Result.Success(); // redelivery: already processed
        }

        foreach (var line in evt.Lines)
        {
            if (line.QtyAccepted <= 0)
            {
                continue; // nothing accepted on this line
            }

            var row = await _posting.PostInAsync(line.SkuId, evt.StoreId, "GRN",
                evt.GoodsReceiptId, evt.GrnNumber, line.QtyAccepted, null, line.BatchId,
                null, ct, evt.TenantId, unitCost: line.UnitCost);
            if (row.IsFailure)
            {
                return Result.Failure(row.Error!);
            }

            await _outbox.AddAsync("InventoryLedger", row.Value!.Id, nameof(InventoryStockReceived),
                new InventoryStockReceived(evt.TenantId, line.SkuId, evt.StoreId,
                    line.QtyAccepted, "GRN", evt.GoodsReceiptId, DateTimeOffset.UtcNow), ct);
        }

        await _uow.SaveChangesAsync(ct);
        return Result.Success();
    }
}
