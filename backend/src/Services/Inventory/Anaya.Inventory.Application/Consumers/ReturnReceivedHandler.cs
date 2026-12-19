using Anaya.Inventory.Application.Repositories;
using Anaya.Inventory.Application.Services;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;

namespace Anaya.Inventory.Application.Consumers;

/// <summary>
/// L6 — consumer of ReturnReceived: the returned goods are physically back
/// in the receiving store, so per SKU (duplicate SKUs aggregated) this posts
/// them back IN (ledger IN, document type RETURN, document id ReturnId,
/// document number the return number) and then quarantines the same
/// quantity, in one transaction. Both steps are required — the trap in
/// integration pass §7.1: quarantine alone only moves available →
/// quarantined and fails when the SKU has sold through, and would otherwise
/// quarantine other available stock instead of the returned goods. Net
/// after L6: physical up, quarantined up, available unchanged — the goods
/// are back, held for inspection. <c>InventoryStockQuarantined</c> is
/// emitted per SKU, mirroring QuarantineStockCommand.
///
/// Idempotent via inbox_events (event id ReturnReceived:{ReturnId}): a
/// redelivery is a no-op. Tenant and store come from the event — the store
/// is non-nullable since 2026-12-19 (required at receipt, §7.2 option (a));
/// an empty store (a stale pre-change payload) fails and the worker
/// nacks/requeues rather than guessing. Every line is validated before any
/// posting, so a failure mutates nothing and the retry re-attempts cleanly.
/// Inbox row, ledger, balances and outbox rows commit in one SaveChanges.
/// </summary>
public sealed class ReturnReceivedHandler
{
    private readonly IInboxStore _inbox;
    private readonly IStockBalanceRepository _balances;
    private readonly StockPostingService _posting;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;

    public ReturnReceivedHandler(IInboxStore inbox, IStockBalanceRepository balances,
        StockPostingService posting, IUnitOfWork uow, IOutboxWriter outbox)
    {
        _inbox = inbox;
        _balances = balances;
        _posting = posting;
        _uow = uow;
        _outbox = outbox;
    }

    public async Task<Result> HandleAsync(ReturnReceived evt, CancellationToken ct = default)
    {
        var eventId = $"ReturnReceived:{evt.ReturnId}";
        if (!await _inbox.TryRecordAsync(eventId, evt.TenantId, ct))
        {
            return Result.Success(); // redelivery: already processed
        }

        if (evt.StoreId == Guid.Empty)
        {
            return Result.Failure(Errors.Validation(
                $"ReturnReceived {evt.ReturnNumber} carries no StoreId; " +
                "cannot post the returned goods in."));
        }

        if (evt.Lines is null || evt.Lines.Count == 0)
        {
            return Result.Failure(Errors.Validation(
                $"ReturnReceived {evt.ReturnNumber} carries no lines; " +
                "cannot post the returned goods in."));
        }

        var lines = evt.Lines
            .GroupBy(l => l.SkuId)
            .Select(g => (SkuId: g.Key, Qty: g.Sum(l => l.QtyReturned),
                AnyNonPositive: g.Any(l => l.QtyReturned <= 0)))
            .ToList();

        foreach (var line in lines)
        {
            if (line.AnyNonPositive || line.Qty <= 0)
            {
                return Result.Failure(Errors.Validation(
                    $"ReturnReceived {evt.ReturnNumber} line for SKU {line.SkuId} has a " +
                    "non-positive returned quantity."));
            }
        }

        foreach (var line in lines)
        {
            // Step 1: the goods are physically back — ledger IN + physical up.
            var row = await _posting.PostInAsync(line.SkuId, evt.StoreId, "RETURN",
                evt.ReturnId, evt.ReturnNumber, line.Qty, null, null, null, ct,
                evt.TenantId);
            if (row.IsFailure)
            {
                return Result.Failure(row.Error!);
            }

            // Step 2: hold exactly those goods for inspection. The balance
            // lookup sees the row PostIn just created/tracked (the repository
            // checks tracked rows first), and available has just risen by the
            // posted quantity, so the quarantine cannot fail on a sold-through
            // SKU — that is the §7.1 trap this ordering avoids.
            var balance = await _balances.GetBySkuStoreForTenantAsync(
                evt.TenantId, line.SkuId, evt.StoreId, ct);
            if (balance is null)
            {
                return Result.Failure(Errors.NotFound("StockBalance"));
            }

            var quarantined = balance.Quarantine(line.Qty);
            if (quarantined.IsFailure)
            {
                return Result.Failure(quarantined.Error!);
            }

            await _outbox.AddAsync("StockBalance", balance.Id,
                nameof(InventoryStockQuarantined),
                new InventoryStockQuarantined(evt.TenantId, line.SkuId, evt.StoreId,
                    line.Qty, null, DateTimeOffset.UtcNow), ct);
        }

        await _uow.SaveChangesAsync(ct);
        return Result.Success();
    }
}
