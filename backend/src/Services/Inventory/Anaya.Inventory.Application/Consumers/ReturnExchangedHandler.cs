using Anaya.Inventory.Application.Repositories;
using Anaya.Inventory.Application.Services;
using Anaya.Inventory.Domain;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;

namespace Anaya.Inventory.Application.Consumers;

/// <summary>
/// L9 — consumer of ReturnExchanged: two stock effects in one transaction.
/// First the returned goods' final disposition, exactly as L7 (release the
/// restocked portion to available, write the disposed portion off with a
/// ledger OUT, document type QUARANTINE_DISPOSAL, document id ReturnId);
/// then the replacement item posts out (ledger OUT, document type EXCHANGE,
/// document id ReturnId). The event carries the returned lines since
/// 2026-12-19 (integration pass §7 option (i)): exchange is a single
/// outcome, so without them the goods L6 quarantined could never leave
/// quarantine. The publisher guards every line fully accounted before
/// emitting; a payload with no lines (a stale pre-change outbox row) fails
/// and the worker nacks/requeues — drain those rows before first run.
///
/// Idempotent via inbox_events (event id ReturnExchanged:{ExchangeId}): a
/// redelivery is a no-op. Tenant and store come from the event (store
/// non-nullable since 2026-12-19; an empty store fails, never guessed).
/// Everything is validated before any movement, including the replacement:
/// its availability is checked after the disposition's restock release (an
/// exchange for the same SKU can hand back a restocked unit), and stock
/// reserved/allocated/quarantined for another channel is never taken — an
/// unfulfillable replacement fails the whole event with nothing mutated.
/// <c>InventoryQuarantineReleased</c> is emitted per disposition portion,
/// mirroring L7; no outbox event for the replacement stock-out, which
/// mirrors Returns' own event. Inbox row, balances, ledger and outbox rows
/// commit in one SaveChanges.
/// </summary>
public sealed class ReturnExchangedHandler
{
    private readonly IInboxStore _inbox;
    private readonly IStockBalanceRepository _balances;
    private readonly StockPostingService _posting;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;

    public ReturnExchangedHandler(IInboxStore inbox, IStockBalanceRepository balances,
        StockPostingService posting, IUnitOfWork uow, IOutboxWriter outbox)
    {
        _inbox = inbox;
        _balances = balances;
        _posting = posting;
        _uow = uow;
        _outbox = outbox;
    }

    public async Task<Result> HandleAsync(ReturnExchanged evt, CancellationToken ct = default)
    {
        var eventId = $"ReturnExchanged:{evt.ExchangeId}";
        if (!await _inbox.TryRecordAsync(eventId, evt.TenantId, ct))
        {
            return Result.Success(); // redelivery: already processed
        }

        if (evt.StoreId == Guid.Empty)
        {
            return Result.Failure(Errors.Validation(
                $"ReturnExchanged for return {evt.ReturnId} carries no StoreId; " +
                "cannot move the returned or replacement stock."));
        }

        if (evt.Lines is null || evt.Lines.Count == 0)
        {
            return Result.Failure(Errors.Validation(
                $"ReturnExchanged for return {evt.ReturnId} carries no returned " +
                "lines; the quarantined goods' disposition is unknown."));
        }

        if (evt.NewSkuId == Guid.Empty || evt.Qty <= 0)
        {
            return Result.Failure(Errors.Validation(
                $"ReturnExchanged for return {evt.ReturnId} carries an invalid " +
                "replacement SKU or quantity."));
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
                    $"ReturnExchanged for return {evt.ReturnId} line for SKU " +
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

        // The replacement must be issuable from uncommitted stock once the
        // disposition has run: a restock release of the same SKU raises
        // available by the released quantity; a disposal leaves it unchanged.
        var replacementBalance = plan.FirstOrDefault(p => p.SkuId == evt.NewSkuId).Balance
            ?? await _balances.GetBySkuStoreForTenantAsync(
                evt.TenantId, evt.NewSkuId, evt.StoreId, ct);
        var restockedOfReplacement = plan
            .Where(p => p.SkuId == evt.NewSkuId).Sum(p => p.Restocked);
        var availableForReplacement =
            (replacementBalance?.Available() ?? 0m) + restockedOfReplacement;
        if (evt.Qty > availableForReplacement)
        {
            return Result.Failure(Errors.Validation(
                $"Cannot post replacement SKU {evt.NewSkuId} out for return " +
                $"{evt.ReturnId}: needs {evt.Qty} but only " +
                $"{availableForReplacement} is available at store {evt.StoreId}."));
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

        var replacement = await _posting.PostOutAsync(evt.NewSkuId, evt.StoreId,
            "EXCHANGE", evt.ReturnId, null, evt.Qty, null, null, null, ct,
            evt.TenantId);
        if (replacement.IsFailure)
        {
            return Result.Failure(replacement.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result.Success();
    }
}
