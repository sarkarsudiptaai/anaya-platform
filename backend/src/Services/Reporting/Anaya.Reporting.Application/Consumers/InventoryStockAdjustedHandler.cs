using Anaya.Reporting.Application.Repositories;
using Anaya.Reporting.Application.Services;
using Anaya.Reporting.Domain;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;

namespace Anaya.Reporting.Application.Consumers;

/// <summary>
/// Consumer of InventoryStockAdjusted: feeds the count-variance inputs.
/// K17 records varianceQty (|QtyDelta|) and adjustmentCount per
/// store/month (the accuracy % stays null — Σ ledger qty counted is not
/// in the event). K20 records shortageQty (|QtyDelta| on negative deltas
/// only) per store/month (the shrinkage % stays null — it needs the
/// shortage value and Net Sales for the count period). Idempotent via
/// inbox_events: the event id is the adjustment id when the adjustment
/// is a document; a cycle-count variance carries no document id, so the
/// event id is the SKU + store + event timestamp — a redelivery carries
/// the same timestamp and is a no-op, while two distinct variances for
/// the same SKU/store in the same tick would collide (documented limit;
/// the DDL carries no count document id for variances).
/// </summary>
public sealed class InventoryStockAdjustedHandler
{
    private readonly IInboxStore _inbox;
    private readonly KpiValueUpdater _updater;
    private readonly IUnitOfWork _uow;

    public InventoryStockAdjustedHandler(IInboxStore inbox, KpiValueUpdater updater,
        IUnitOfWork uow)
    {
        _inbox = inbox;
        _updater = updater;
        _uow = uow;
    }

    public async Task<Result> HandleAsync(InventoryStockAdjusted evt, CancellationToken ct = default)
    {
        var eventId = evt.AdjustmentId is not null
            ? $"InventoryStockAdjusted:{evt.AdjustmentId}"
            : $"InventoryStockAdjusted:CYCLE_COUNT:{evt.SkuId}:{evt.StoreId}:{evt.OccurredAt:O}";
        if (!await _inbox.TryRecordAsync(eventId, evt.TenantId, ct))
        {
            return Result.Success(); // redelivery: already processed
        }

        var month = PeriodKeys.Month(evt.OccurredAt);
        var store = KpiDimensions.ForStore(evt.StoreId);
        var magnitude = Math.Abs(evt.QtyDelta);

        var accuracy = await _updater.AddDeltaAsync(evt.TenantId, "K17", month, store,
            new Dictionary<string, decimal>
            {
                ["varianceQty"] = magnitude,
                ["adjustmentCount"] = 1m,
            }, eventId, ct, KpiValue.Recorded);
        if (accuracy.IsFailure)
        {
            return Result.Failure(accuracy.Error!);
        }

        if (evt.QtyDelta < 0)
        {
            var shrinkage = await _updater.AddDeltaAsync(evt.TenantId, "K20", month, store,
                new Dictionary<string, decimal> { ["shortageQty"] = magnitude },
                eventId, ct, KpiValue.Recorded);
            if (shrinkage.IsFailure)
            {
                return Result.Failure(shrinkage.Error!);
            }
        }

        await _uow.SaveChangesAsync(ct);
        return Result.Success();
    }
}
