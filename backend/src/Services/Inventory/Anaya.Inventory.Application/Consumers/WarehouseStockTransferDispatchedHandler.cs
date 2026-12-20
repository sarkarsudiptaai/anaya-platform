using Anaya.Inventory.Application.Repositories;
using Anaya.Inventory.Application.Services;
using Anaya.Inventory.Domain;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;

namespace Anaya.Inventory.Application.Consumers;

/// <summary>
/// L12 — consumer of WarehouseStockTransferDispatched: the transfer has
/// left the source store, so this posts every sent line out of
/// FromStoreId (ledger TRANSFER_OUT, document type TRANSFER — the existing
/// transfer convention — document id the
/// Warehouse TransferId, document number the transfer number; duplicate
/// SKUs aggregated into one row per SKU). From dispatch until receipt the
/// goods are in neither store's available stock: that gap is genuine
/// in-transit stock, modelled since Slice 8 as the destination balance's in-transit bucket
/// (S-E8.2, never in ATP); the ledger pair
/// TRANSFER/TransferId TRANSFER_OUT here and TRANSFER_IN at L13 is the trace. Stock
/// reserved/allocated/quarantined for another channel is never taken, so
/// a dispatch that would break a hold fails and the worker nacks/requeues.
///
/// Idempotent via inbox_events (event id
/// WarehouseStockTransferDispatched:{TransferId}): a redelivery is a
/// no-op. Tenant and stores come from the event; a payload with no lines
/// (a stale pre-2026-12-19 payload, which carried none) fails and
/// requeues rather than silently skipping the movement. Every line is
/// validated before any posting, so a failure mutates nothing and the
/// retry re-attempts cleanly. No Inventory outbox event is emitted: the
/// stock-out mirrors Warehouse's own event, already on the bus.
/// </summary>
public sealed class WarehouseStockTransferDispatchedHandler
{
    private readonly IInboxStore _inbox;
    private readonly IStockBalanceRepository _balances;
    private readonly StockPostingService _posting;
    private readonly IUnitOfWork _uow;

    public WarehouseStockTransferDispatchedHandler(IInboxStore inbox,
        IStockBalanceRepository balances, StockPostingService posting, IUnitOfWork uow)
    {
        _inbox = inbox;
        _balances = balances;
        _posting = posting;
        _uow = uow;
    }

    public async Task<Result> HandleAsync(WarehouseStockTransferDispatched evt,
        CancellationToken ct = default)
    {
        var eventId = $"WarehouseStockTransferDispatched:{evt.TransferId}";
        if (!await _inbox.TryRecordAsync(eventId, evt.TenantId, ct))
        {
            return Result.Success(); // redelivery: already processed
        }

        if (evt.FromStoreId == Guid.Empty || evt.ToStoreId == Guid.Empty
            || evt.FromStoreId == evt.ToStoreId)
        {
            return Result.Failure(Errors.Validation(
                $"WarehouseStockTransferDispatched {evt.TransferNumber} carries a " +
                "missing or identical source/destination store; cannot post stock out."));
        }

        if (evt.Lines is null || evt.Lines.Count == 0)
        {
            return Result.Failure(Errors.Validation(
                $"WarehouseStockTransferDispatched {evt.TransferNumber} carries no lines; " +
                "cannot post stock out."));
        }

        var lines = evt.Lines
            .GroupBy(l => l.SkuId)
            .Select(g => (SkuId: g.Key, Qty: g.Sum(l => l.Qty),
                AnyNonPositive: g.Any(l => l.Qty <= 0)))
            .ToList();

        // Validate every SKU before posting any, so a short line cannot
        // leave a half-posted transfer behind.
        foreach (var line in lines)
        {
            if (line.SkuId == Guid.Empty || line.AnyNonPositive || line.Qty <= 0)
            {
                return Result.Failure(Errors.Validation(
                    $"WarehouseStockTransferDispatched {evt.TransferNumber} line for " +
                    $"SKU {line.SkuId} has a missing SKU or a non-positive quantity."));
            }

            var balance = await _balances.GetBySkuStoreForTenantAsync(
                evt.TenantId, line.SkuId, evt.FromStoreId, ct);
            var available = balance?.Available() ?? 0m;
            if (line.Qty > available)
            {
                return Result.Failure(Errors.Validation(
                    $"Cannot post transfer {evt.TransferNumber} out: SKU {line.SkuId} " +
                    $"needs {line.Qty} but only {available} is available at store " +
                    $"{evt.FromStoreId}."));
            }
        }

        foreach (var line in lines)
        {
            var row = await _posting.PostOutAsync(line.SkuId, evt.FromStoreId, "TRANSFER",
                evt.TransferId, evt.TransferNumber, line.Qty, null, null, null, ct,
                evt.TenantId, InventoryLedger.TransferOut);
            if (row.IsFailure)
            {
                return Result.Failure(row.Error!);
            }
            // S-E8.2: goods now sit in destination in-transit bucket (not ATP).
            var transit = await _posting.AddInTransitAsync(line.SkuId, evt.ToStoreId,
                line.Qty, ct, evt.TenantId);
            if (transit.IsFailure) return Result.Failure(transit.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result.Success();
    }
}
