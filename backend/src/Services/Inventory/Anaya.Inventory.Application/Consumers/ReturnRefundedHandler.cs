using Anaya.Inventory.Application.Repositories;
using Anaya.Inventory.Application.Services;
using Anaya.Inventory.Domain;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;

namespace Anaya.Inventory.Application.Consumers;

/// <summary>
/// L10 — consumer of ReturnRefunded: the returned goods' final disposition
/// only, exactly as L7 — per SKU (duplicate SKUs aggregated) release the
/// restocked portion to available (no ledger row; the IN posted at receipt,
/// L6) and write the disposed portion off (physical down, ledger OUT,
/// document type QUARANTINE_DISPOSAL, document id ReturnId), in one
/// transaction. The money leg is Finance's (integration pass §7.3) and is
/// not touched here. The event carries the returned lines since 2026-12-19
/// (§7 option (i)): refund is a single outcome, so without them the goods
/// L6 quarantined could never leave quarantine. The publisher guards every
/// line fully accounted before processing the refund; a payload with no
/// lines (a stale pre-change outbox row) fails and the worker
/// nacks/requeues — drain those rows before first run.
///
/// Idempotent via inbox_events (event id ReturnRefunded:{RefundId}): a
/// redelivery is a no-op. Tenant and store come from the event (store
/// non-nullable since 2026-12-19; an empty store fails, never guessed).
/// Every SKU is validated before any movement — a balance with less
/// quarantined than the disposition claims (L6 has not landed, or the
/// payload is corrupt) fails the whole event with nothing mutated, never a
/// silent skip. <c>InventoryQuarantineReleased</c> is emitted per portion
/// moved, mirroring L7. Inbox row, balances, ledger and outbox rows commit
/// in one SaveChanges.
/// </summary>
public sealed class ReturnRefundedHandler
{
    private readonly IInboxStore _inbox;
    private readonly IStockBalanceRepository _balances;
    private readonly StockPostingService _posting;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;

    public ReturnRefundedHandler(IInboxStore inbox, IStockBalanceRepository balances,
        StockPostingService posting, IUnitOfWork uow, IOutboxWriter outbox)
    {
        _inbox = inbox;
        _balances = balances;
        _posting = posting;
        _uow = uow;
        _outbox = outbox;
    }

    public async Task<Result> HandleAsync(ReturnRefunded evt, CancellationToken ct = default)
    {
        var eventId = $"ReturnRefunded:{evt.RefundId}";
        if (!await _inbox.TryRecordAsync(eventId, evt.TenantId, ct))
        {
            return Result.Success(); // redelivery: already processed
        }

        if (evt.StoreId == Guid.Empty)
        {
            return Result.Failure(Errors.Validation(
                $"ReturnRefunded for return {evt.ReturnId} carries no StoreId; " +
                "cannot release the quarantined goods."));
        }

        if (evt.Lines is null || evt.Lines.Count == 0)
        {
            return Result.Failure(Errors.Validation(
                $"ReturnRefunded for return {evt.ReturnId} carries no returned " +
                "lines; the quarantined goods' disposition is unknown."));
        }

        var lines = evt.Lines
            .GroupBy(l => l.SkuId)
            .Select(g => (SkuId: g.Key,
                Restocked: g.Sum(l => l.QtyRestocked),
                Disposed: g.Sum(l => l.QtyDisposed),
                Invalid: g.Any(l => l.QtyReturned <= 0 || l.QtyRestocked < 0
                    || l.QtyDisposed < 0
                    || l.QtyRestocked + l.QtyDisposed > l.QtyReturned)))
            .ToList();

        // Resolve and check every balance before moving any quantity.
        var plan = new List<(Guid SkuId, decimal Restocked, decimal Disposed,
            StockBalance Balance)>();
        foreach (var line in lines)
        {
            if (line.Invalid)
            {
                return Result.Failure(Errors.Validation(
                    $"ReturnRefunded for return {evt.ReturnId} line for SKU " +
                    $"{line.SkuId} has an invalid disposition quantity."));
            }

            if (line.Restocked + line.Disposed == 0)
            {
                continue; // nothing to move for this SKU
            }

            var balance = await _balances.GetBySkuStoreForTenantAsync(
                evt.TenantId, line.SkuId, evt.StoreId, ct);
            if (balance is null
                || line.Restocked + line.Disposed > balance.QuarantinedQty)
            {
                return Result.Failure(Errors.Validation(
                    $"Cannot disposition {line.Restocked + line.Disposed} of SKU " +
                    $"{line.SkuId} for return {evt.ReturnId}: only " +
                    $"{balance?.QuarantinedQty ?? 0m} is quarantined at store " +
                    $"{evt.StoreId} (the receipt leg L6 may not have landed yet)."));
            }

            plan.Add((line.SkuId, line.Restocked, line.Disposed, balance));
        }

        foreach (var (skuId, restocked, disposed, balance) in plan)
        {
            if (restocked > 0)
            {
                var released = balance.ReleaseQuarantined(restocked);
                if (released.IsFailure)
                {
                    return Result.Failure(released.Error!);
                }

                await _outbox.AddAsync("StockBalance", balance.Id,
                    nameof(InventoryQuarantineReleased),
                    new InventoryQuarantineReleased(evt.TenantId, skuId, evt.StoreId,
                        restocked, DateTimeOffset.UtcNow), ct);
            }

            if (disposed > 0)
            {
                var writtenOff = balance.DisposeQuarantined(disposed);
                if (writtenOff.IsFailure)
                {
                    return Result.Failure(writtenOff.Error!);
                }

                // The balance move already happened above; this only writes
                // the audit row (posting a second OUT would double-count).
                var outRow = await _posting.PostLedgerOnlyAsync(skuId, evt.StoreId,
                    "QUARANTINE_DISPOSAL", evt.ReturnId, null,
                    InventoryLedger.Out, disposed, null, null, null, evt.TenantId);
                if (outRow.IsFailure)
                {
                    return Result.Failure(outRow.Error!);
                }

                await _outbox.AddAsync("StockBalance", balance.Id,
                    nameof(InventoryQuarantineReleased),
                    new InventoryQuarantineReleased(evt.TenantId, skuId, evt.StoreId,
                        disposed, DateTimeOffset.UtcNow), ct);
            }
        }

        await _uow.SaveChangesAsync(ct);
        return Result.Success();
    }
}
