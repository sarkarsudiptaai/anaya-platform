using Anaya.Reporting.Application.Repositories;
using Anaya.Reporting.Application.Services;
using Anaya.Reporting.Domain;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;

namespace Anaya.Reporting.Application.Consumers;

/// <summary>
/// Consumer of PosSaleVoided: reverses the sale components the
/// PosSaleCompleted consumer added, with negative deltas on the same
/// keys (same store, same day/week/month — the void's OccurredAt is the
/// void time, so a void in a later period reverses into the void's
/// period, not the sale's; the event carries no sale date, and none is
/// invented). Idempotent via inbox_events: the event id is the sale id.
/// </summary>
public sealed class PosSaleVoidedHandler
{
    private readonly IInboxStore _inbox;
    private readonly KpiValueUpdater _updater;
    private readonly IUnitOfWork _uow;

    public PosSaleVoidedHandler(IInboxStore inbox, KpiValueUpdater updater, IUnitOfWork uow)
    {
        _inbox = inbox;
        _updater = updater;
        _uow = uow;
    }

    public async Task<Result> HandleAsync(PosSaleVoided evt, CancellationToken ct = default)
    {
        var eventId = $"PosSaleVoided:{evt.SaleId}";
        if (!await _inbox.TryRecordAsync(eventId, evt.TenantId, ct))
        {
            return Result.Success(); // redelivery: already processed
        }

        var day = PeriodKeys.Day(evt.OccurredAt);
        var week = PeriodKeys.Week(evt.OccurredAt);
        var month = PeriodKeys.Month(evt.OccurredAt);
        var store = KpiDimensions.ForStore(evt.StoreId);
        var totalUnits = evt.Lines.Sum(l => l.Qty);

        foreach (var kpiId in new[] { "K01", "K02", "K04" })
        {
            var r = await _updater.AddDeltaAsync(evt.TenantId, kpiId, day, store,
                new Dictionary<string, decimal> { ["netSales"] = -evt.GrandTotal },
                eventId, ct);
            if (r.IsFailure)
            {
                return Result.Failure(r.Error!);
            }
        }

        foreach (var line in evt.Lines)
        {
            var r = await _updater.AddDeltaAsync(evt.TenantId, "K05", week,
                KpiDimensions.ForSkuInStore(line.SkuId, evt.StoreId),
                new Dictionary<string, decimal> { ["unitsSold"] = -line.Qty },
                eventId, ct);
            if (r.IsFailure)
            {
                return Result.Failure(r.Error!);
            }
        }

        var bill = await _updater.AddDeltaAsync(evt.TenantId, "K08", day, store,
            new Dictionary<string, decimal>
            {
                ["netSales"] = -evt.GrandTotal,
                ["billCount"] = -1m,
            }, eventId, ct);
        if (bill.IsFailure)
        {
            return Result.Failure(bill.Error!);
        }

        var upt = await _updater.AddDeltaAsync(evt.TenantId, "K09", day, store,
            new Dictionary<string, decimal>
            {
                ["unitsSold"] = -totalUnits,
                ["billCount"] = -1m,
            }, eventId, ct);
        if (upt.IsFailure)
        {
            return Result.Failure(upt.Error!);
        }

        foreach (var line in evt.Lines)
        {
            var r = await _updater.AddDeltaAsync(evt.TenantId, "K47", month,
                KpiDimensions.ForSkuInStore(line.SkuId, evt.StoreId),
                new Dictionary<string, decimal> { ["actualQty"] = -line.Qty },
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
