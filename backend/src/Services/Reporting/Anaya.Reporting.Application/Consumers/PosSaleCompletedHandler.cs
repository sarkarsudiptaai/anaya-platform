using Anaya.Reporting.Application.Repositories;
using Anaya.Reporting.Application.Services;
using Anaya.Reporting.Domain;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;

namespace Anaya.Reporting.Application.Consumers;

/// <summary>
/// Consumer of PosSaleCompleted: feeds the daily sales core from the
/// billed sale. Idempotent via inbox_events: the event id is the sale
/// id, so a redelivery is a no-op. The tenant and store come from the
/// event. Only the event payload is used — no cross-service reads.
///
/// Fed: K01/K02 (netSales = the billed grand total — the event carries no
/// per-line amounts, so line-level net sales cannot be reconstructed),
/// K04 (store-day netSales; the per-category split is not fed — the
/// category of a SKU is not in the event), K05 (unitsSold per SKU/week),
/// K08 (netSales + billCount), K09 (unitsSold + billCount), K47 actuals
/// (actualQty per SKU/store/month).
///
/// NOT fed from this event, named gaps (see KpiCoverage): K27 — the event
/// carries no discount amounts; K36 — no tender breakdown; K42 — no
/// customer id, so identified sales cannot be attributed.
/// </summary>
public sealed class PosSaleCompletedHandler
{
    private readonly IInboxStore _inbox;
    private readonly KpiValueUpdater _updater;
    private readonly IUnitOfWork _uow;

    public PosSaleCompletedHandler(IInboxStore inbox, KpiValueUpdater updater, IUnitOfWork uow)
    {
        _inbox = inbox;
        _updater = updater;
        _uow = uow;
    }

    public async Task<Result> HandleAsync(PosSaleCompleted evt, CancellationToken ct = default)
    {
        var eventId = $"PosSaleCompleted:{evt.SaleId}";
        if (!await _inbox.TryRecordAsync(eventId, evt.TenantId, ct))
        {
            return Result.Success(); // redelivery: already processed
        }

        var day = PeriodKeys.Day(evt.OccurredAt);
        var week = PeriodKeys.Week(evt.OccurredAt);
        var month = PeriodKeys.Month(evt.OccurredAt);
        var store = KpiDimensions.ForStore(evt.StoreId);
        var totalUnits = evt.Lines.Sum(l => l.Qty);

        // K01 Net Sales, K02 Daily Sales, K04 Category Sales (store-day
        // total — the per-category split is not in the event).
        foreach (var kpiId in new[] { "K01", "K02", "K04" })
        {
            var r = await _updater.AddDeltaAsync(evt.TenantId, kpiId, day, store,
                new Dictionary<string, decimal> { ["netSales"] = evt.GrandTotal },
                eventId, ct);
            if (r.IsFailure)
            {
                return Result.Failure(r.Error!);
            }
        }

        // K05 SKU Sales (units per SKU/store/week).
        foreach (var line in evt.Lines)
        {
            var r = await _updater.AddDeltaAsync(evt.TenantId, "K05", week,
                KpiDimensions.ForSkuInStore(line.SkuId, evt.StoreId),
                new Dictionary<string, decimal> { ["unitsSold"] = line.Qty },
                eventId, ct);
            if (r.IsFailure)
            {
                return Result.Failure(r.Error!);
            }
        }

        // K08 Average Bill Value, K09 Units per Transaction.
        var bill = await _updater.AddDeltaAsync(evt.TenantId, "K08", day, store,
            new Dictionary<string, decimal>
            {
                ["netSales"] = evt.GrandTotal,
                ["billCount"] = 1m,
            }, eventId, ct);
        if (bill.IsFailure)
        {
            return Result.Failure(bill.Error!);
        }

        var upt = await _updater.AddDeltaAsync(evt.TenantId, "K09", day, store,
            new Dictionary<string, decimal>
            {
                ["unitsSold"] = totalUnits,
                ["billCount"] = 1m,
            }, eventId, ct);
        if (upt.IsFailure)
        {
            return Result.Failure(upt.Error!);
        }

        // K47 actuals input: actual qty per SKU/store/month (the forecast
        // period is monthly in Planning; WAPE/Bias arrive with the
        // ForecastEvaluated event).
        foreach (var line in evt.Lines)
        {
            var r = await _updater.AddDeltaAsync(evt.TenantId, "K47", month,
                KpiDimensions.ForSkuInStore(line.SkuId, evt.StoreId),
                new Dictionary<string, decimal> { ["actualQty"] = line.Qty },
                eventId, ct);
            if (r.IsFailure)
            {
                return Result.Failure(r.Error!);
            }
        }

        await _uow.SaveChangesAsync(ct);
        return Result.Success();
    }
}
