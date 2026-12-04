using Anaya.Inventory.Application.Repositories;
using Anaya.Inventory.Application.Services;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;

namespace Anaya.Inventory.Application.Consumers;

/// <summary>
/// Consumer of ProductionReceiptPosted: posts finished goods into stock
/// (ledger IN row + physical stock up) and emits <c>InventoryStockReceived</c>.
/// Idempotent via inbox_events: the event id is the receipt id, so a
/// redelivery is a no-op. The tenant and the store both come from the event,
/// never from the ambient provider or a guess — Production puts the work
/// order's store on the event (store_id on work_orders, added 2026-12-04).
/// </summary>
public sealed class ProductionReceiptPostedHandler
{
    private readonly IInboxStore _inbox;
    private readonly StockPostingService _posting;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;

    public ProductionReceiptPostedHandler(IInboxStore inbox, StockPostingService posting,
        IUnitOfWork uow, IOutboxWriter outbox)
    {
        _inbox = inbox;
        _posting = posting;
        _uow = uow;
        _outbox = outbox;
    }

    public async Task<Result> HandleAsync(ProductionReceiptPosted evt,
        CancellationToken ct = default)
    {
        var eventId = $"ProductionReceiptPosted:{evt.ProductionReceiptId}";
        if (!await _inbox.TryRecordAsync(eventId, evt.TenantId, ct))
        {
            return Result.Success(); // redelivery: already processed
        }

        var row = await _posting.PostInAsync(evt.FgSkuId, evt.StoreId, "WORK_ORDER",
            evt.WorkOrderId, null, evt.QtyReceived, null, evt.BatchId, null, ct,
            evt.TenantId);
        if (row.IsFailure)
        {
            return Result.Failure(row.Error!);
        }

        await _outbox.AddAsync("InventoryLedger", row.Value!.Id, nameof(InventoryStockReceived),
            new InventoryStockReceived(evt.TenantId, evt.FgSkuId, evt.StoreId, evt.QtyReceived,
                "WORK_ORDER", evt.WorkOrderId, DateTimeOffset.UtcNow), ct);

        await _uow.SaveChangesAsync(ct);
        return Result.Success();
    }
}
