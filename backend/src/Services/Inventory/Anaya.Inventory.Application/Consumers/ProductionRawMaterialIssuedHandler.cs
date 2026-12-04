using Anaya.Inventory.Application.Repositories;
using Anaya.Inventory.Application.Services;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;

namespace Anaya.Inventory.Application.Consumers;

/// <summary>
/// Consumer of ProductionRawMaterialIssued: decrements raw stock (ledger OUT
/// row + physical stock down, from uncommitted stock only). Idempotent via
/// inbox_events: the event id is the issue id, so a redelivery is a no-op.
/// The tenant and the store both come from the event, never from the ambient
/// provider or a guess — Production puts the work order's store on the event
/// (store_id on work_orders, added 2026-12-04).
///
/// No Inventory outbox event is emitted: the stock-out mirrors Production's
/// own event, which is already on the bus — re-emitting it would be noise.
/// </summary>
public sealed class ProductionRawMaterialIssuedHandler
{
    private readonly IInboxStore _inbox;
    private readonly StockPostingService _posting;
    private readonly IUnitOfWork _uow;

    public ProductionRawMaterialIssuedHandler(IInboxStore inbox, StockPostingService posting,
        IUnitOfWork uow)
    {
        _inbox = inbox;
        _posting = posting;
        _uow = uow;
    }

    public async Task<Result> HandleAsync(ProductionRawMaterialIssued evt,
        CancellationToken ct = default)
    {
        var eventId = $"ProductionRawMaterialIssued:{evt.RawMaterialIssueId}";
        if (!await _inbox.TryRecordAsync(eventId, evt.TenantId, ct))
        {
            return Result.Success(); // redelivery: already processed
        }

        var row = await _posting.PostOutAsync(evt.RawSkuId, evt.StoreId, "WORK_ORDER",
            evt.WorkOrderId, null, evt.QtyIssued, null, null, null, ct, evt.TenantId);
        if (row.IsFailure)
        {
            return Result.Failure(row.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result.Success();
    }
}
