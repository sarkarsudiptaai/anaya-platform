using Anaya.Inventory.Application.Repositories;
using Anaya.Inventory.Application.Services;
using Anaya.Inventory.Domain;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;

namespace Anaya.Inventory.Application.Consumers;

/// <summary>
/// L13 — consumer of WarehouseStockTransferReceived: the transfer has
/// arrived, so this posts every received line into ToStoreId (ledger
/// TRANSFER_IN, document type TRANSFER — the existing transfer convention —
/// document id
/// the Warehouse TransferId, document number the transfer number;
/// duplicate SKUs aggregated into one row per SKU). Only QtyReceived is
/// posted: on a short receipt (sent 10, received 8) the missing 2 stay in
/// neither store — L12 already took all 10 out of the source — until
/// Exceptions resolves the shortfall; since Slice 8 the missing quantity
/// stays visible in the destination in-transit bucket (S-E8.2). A line received as
/// zero posts nothing for that SKU; an all-zero receipt is a successful
/// no-movement, still inbox-recorded.
///
/// Idempotent via inbox_events (event id
/// WarehouseStockTransferReceived:{TransferId}): a redelivery is a no-op.
/// Tenant and stores come from the event; a payload with no lines (a stale
/// pre-2026-12-19 payload, which carried none) fails and requeues rather
/// than silently skipping the movement. Every line is validated before
/// any posting, so a failure mutates nothing and the retry re-attempts
/// cleanly. No Inventory outbox event is emitted: the stock-in mirrors
/// Warehouse's own event, already on the bus.
/// </summary>
public sealed class WarehouseStockTransferReceivedHandler
{
    private readonly IInboxStore _inbox;
    private readonly StockPostingService _posting;
    private readonly IUnitOfWork _uow;

    public WarehouseStockTransferReceivedHandler(IInboxStore inbox,
        StockPostingService posting, IUnitOfWork uow)
    {
        _inbox = inbox;
        _posting = posting;
        _uow = uow;
    }

    public async Task<Result> HandleAsync(WarehouseStockTransferReceived evt,
        CancellationToken ct = default)
    {
        var eventId = $"WarehouseStockTransferReceived:{evt.TransferId}";
        if (!await _inbox.TryRecordAsync(eventId, evt.TenantId, ct))
        {
            return Result.Success(); // redelivery: already processed
        }

        if (evt.FromStoreId == Guid.Empty || evt.ToStoreId == Guid.Empty
            || evt.FromStoreId == evt.ToStoreId)
        {
            return Result.Failure(Errors.Validation(
                $"WarehouseStockTransferReceived {evt.TransferNumber} carries a " +
                "missing or identical source/destination store; cannot post stock in."));
        }

        if (evt.Lines is null || evt.Lines.Count == 0)
        {
            return Result.Failure(Errors.Validation(
                $"WarehouseStockTransferReceived {evt.TransferNumber} carries no lines; " +
                "cannot post stock in."));
        }

        var lines = evt.Lines
            .GroupBy(l => l.SkuId)
            .Select(g => (SkuId: g.Key, QtyReceived: g.Sum(l => l.QtyReceived),
                AnyNegative: g.Any(l => l.QtyReceived < 0)))
            .ToList();

        // Validate every SKU before posting any, so a bad line cannot leave
        // a half-posted receipt behind. Zero is a legitimate short receipt
        // (nothing arrived for that SKU) and posts nothing; negative is not.
        foreach (var line in lines)
        {
            if (line.SkuId == Guid.Empty || line.AnyNegative)
            {
                return Result.Failure(Errors.Validation(
                    $"WarehouseStockTransferReceived {evt.TransferNumber} line for " +
                    $"SKU {line.SkuId} has a missing SKU or a negative received quantity."));
            }
        }

        foreach (var line in lines.Where(l => l.QtyReceived > 0))
        {
            var reduced = await _posting.ReduceInTransitAsync(line.SkuId, evt.ToStoreId,
                line.QtyReceived, ct, evt.TenantId);
            if (reduced.IsFailure) return Result.Failure(reduced.Error!);
            var row = await _posting.PostInAsync(line.SkuId, evt.ToStoreId, "TRANSFER",
                evt.TransferId, evt.TransferNumber, line.QtyReceived, null, null, null, ct,
                evt.TenantId, InventoryLedger.TransferIn);
            if (row.IsFailure)
            {
                return Result.Failure(row.Error!);
            }
        }

        await _uow.SaveChangesAsync(ct);
        return Result.Success();
    }
}
