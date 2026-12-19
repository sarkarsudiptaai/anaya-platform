using Anaya.Inventory.Application.Repositories;
using Anaya.Inventory.Application.Services;
using Anaya.Inventory.Domain;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;

namespace Anaya.Inventory.Application.Consumers;

/// <summary>
/// L8 — consumer of ReturnDisposed: every returned good failed inspection,
/// so per SKU (duplicate SKUs aggregated) the disposed quantity is written
/// off — quarantined hold lifts, physical stock down, one ledger OUT row
/// (document type QUARANTINE_DISPOSAL, document id ReturnId, document
/// number the return number). The ledger row is written here exactly once:
/// the balance move plus a ledger-only row, the same shape
/// DisposeQuarantinedStockCommand writes — posting a second OUT would
/// double-count. <c>InventoryQuarantineReleased</c> is emitted per SKU,
/// mirroring that command. (A return with anything restocked takes the
/// restock outcome instead and arrives as ReturnRestocked, L7.)
///
/// Idempotent via inbox_events (event id ReturnDisposed:{ReturnId}): a
/// redelivery is a no-op. Tenant and store come from the event (store
/// non-nullable since 2026-12-19; an empty store fails and the worker
/// nacks/requeues). Every SKU is validated before any write-off — a balance
/// with less quarantined than the event claims (L6 has not landed, or the
/// payload is corrupt) fails the whole event with nothing mutated, never a
/// silent skip. Inbox row, balances, ledger and outbox rows commit in one
/// SaveChanges.
/// </summary>
public sealed class ReturnDisposedHandler
{
    private readonly IInboxStore _inbox;
    private readonly IStockBalanceRepository _balances;
    private readonly StockPostingService _posting;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;

    public ReturnDisposedHandler(IInboxStore inbox, IStockBalanceRepository balances,
        StockPostingService posting, IUnitOfWork uow, IOutboxWriter outbox)
    {
        _inbox = inbox;
        _balances = balances;
        _posting = posting;
        _uow = uow;
        _outbox = outbox;
    }

    public async Task<Result> HandleAsync(ReturnDisposed evt, CancellationToken ct = default)
    {
        var eventId = $"ReturnDisposed:{evt.ReturnId}";
        if (!await _inbox.TryRecordAsync(eventId, evt.TenantId, ct))
        {
            return Result.Success(); // redelivery: already processed
        }

        if (evt.StoreId == Guid.Empty)
        {
            return Result.Failure(Errors.Validation(
                $"ReturnDisposed {evt.ReturnNumber} carries no StoreId; " +
                "cannot write the quarantined goods off."));
        }

        if (evt.Lines is null || evt.Lines.Count == 0)
        {
            return Result.Failure(Errors.Validation(
                $"ReturnDisposed {evt.ReturnNumber} carries no lines; " +
                "cannot write the quarantined goods off."));
        }

        var lines = evt.Lines
            .GroupBy(l => l.SkuId)
            .Select(g => (SkuId: g.Key, Disposed: g.Sum(l => l.QtyDisposed),
                Invalid: g.Any(l => l.QtyReturned <= 0 || l.QtyRestocked < 0
                    || l.QtyDisposed < 0
                    || l.QtyRestocked + l.QtyDisposed > l.QtyReturned)))
            .ToList();

        // Resolve and check every balance before writing anything off.
        var plan = new List<(Guid SkuId, decimal Disposed, StockBalance Balance)>();
        foreach (var line in lines)
        {
            if (line.Invalid)
            {
                return Result.Failure(Errors.Validation(
                    $"ReturnDisposed {evt.ReturnNumber} line for SKU {line.SkuId} has " +
                    "an invalid disposition quantity."));
            }

            if (line.Disposed == 0)
            {
                continue; // nothing to write off for this SKU
            }

            var balance = await _balances.GetBySkuStoreForTenantAsync(
                evt.TenantId, line.SkuId, evt.StoreId, ct);
            if (balance is null || line.Disposed > balance.QuarantinedQty)
            {
                return Result.Failure(Errors.Validation(
                    $"Cannot dispose {line.Disposed} of SKU {line.SkuId} for return " +
                    $"{evt.ReturnNumber}: only {balance?.QuarantinedQty ?? 0m} is " +
                    $"quarantined at store {evt.StoreId} (the receipt leg L6 may " +
                    "not have landed yet)."));
            }

            plan.Add((line.SkuId, line.Disposed, balance));
        }

        foreach (var (skuId, disposed, balance) in plan)
        {
            var writtenOff = balance.DisposeQuarantined(disposed);
            if (writtenOff.IsFailure)
            {
                return Result.Failure(writtenOff.Error!);
            }

            // The balance move already happened above; this only writes the
            // audit row.
            var outRow = await _posting.PostLedgerOnlyAsync(skuId, evt.StoreId,
                "QUARANTINE_DISPOSAL", evt.ReturnId, evt.ReturnNumber,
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

        await _uow.SaveChangesAsync(ct);
        return Result.Success();
    }
}
