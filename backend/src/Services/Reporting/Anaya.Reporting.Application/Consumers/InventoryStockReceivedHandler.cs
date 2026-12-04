using Anaya.Reporting.Application.Repositories;
using Anaya.Reporting.Application.Services;
using Anaya.Reporting.Domain;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;

namespace Anaya.Reporting.Application.Consumers;

/// <summary>
/// Consumer of InventoryStockReceived: feeds the stock inputs. The event
/// carries quantities only — no unit cost, no on-hand total, no available
/// total — so what is recorded is the received quantity itself, and the
/// values stay null until the missing input arrives (never invented):
/// K11 records qtyReceived per SKU/store/month (the ageing value needs
/// unit cost — the spec's "needs unit cost from the event" does not hold:
/// the event carries none); K13 records qtyReceived per SKU/store/day
/// plus avgDailyQtySold read from this service's own K09 history
/// (trailing 28 days — the on-hand qty itself is not in the event, so
/// the days-of-cover value stays null until a stock-balance snapshot
/// event exists); K15 records qtyReceived per SKU/store/day (the
/// availability rate needs the count of active SKU-locations, which
/// comes from the master data, not events). Idempotent via inbox_events:
/// the event id is document + SKU, because one receipt event is emitted
/// per posting line.
/// </summary>
public sealed class InventoryStockReceivedHandler
{
    private readonly IInboxStore _inbox;
    private readonly KpiValueUpdater _updater;
    private readonly IKpiValueRepository _values;
    private readonly IUnitOfWork _uow;

    public InventoryStockReceivedHandler(IInboxStore inbox, KpiValueUpdater updater,
        IKpiValueRepository values, IUnitOfWork uow)
    {
        _inbox = inbox;
        _updater = updater;
        _values = values;
        _uow = uow;
    }

    public async Task<Result> HandleAsync(InventoryStockReceived evt, CancellationToken ct = default)
    {
        var eventId = $"InventoryStockReceived:{evt.DocumentId}:{evt.SkuId}";
        if (!await _inbox.TryRecordAsync(eventId, evt.TenantId, ct))
        {
            return Result.Success(); // redelivery: already processed
        }

        var day = PeriodKeys.Day(evt.OccurredAt);
        var month = PeriodKeys.Month(evt.OccurredAt);
        var skuStore = KpiDimensions.ForSkuInStore(evt.SkuId, evt.StoreId);

        var ageing = await _updater.AddDeltaAsync(evt.TenantId, "K11", month, skuStore,
            new Dictionary<string, decimal> { ["qtyReceived"] = evt.Qty },
            eventId, ct, KpiValue.Recorded);
        if (ageing.IsFailure)
        {
            return Result.Failure(ageing.Error!);
        }

        // K13: the trailing 28-day average daily qty sold, read from this
        // service's own K09 rows (an in-service read, not a cross-service
        // read). The on-hand qty is not in the event, so the value stays
        // null — see the class comment.
        var avgDaily = await AverageDailyQtySoldAsync(evt, ct);
        var cover = await _updater.AddDeltaAsync(evt.TenantId, "K13", day, skuStore,
            new Dictionary<string, decimal>
            {
                ["qtyReceived"] = evt.Qty,
                ["avgDailyQtySold"] = avgDaily,
            }, eventId, ct, KpiValue.Recorded);
        if (cover.IsFailure)
        {
            return Result.Failure(cover.Error!);
        }

        var availability = await _updater.AddDeltaAsync(evt.TenantId, "K15", day, skuStore,
            new Dictionary<string, decimal> { ["qtyReceived"] = evt.Qty },
            eventId, ct, KpiValue.Recorded);
        if (availability.IsFailure)
        {
            return Result.Failure(availability.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result.Success();
    }

    private async Task<decimal> AverageDailyQtySoldAsync(InventoryStockReceived evt,
        CancellationToken ct)
    {
        var days = PeriodKeys.TrailingDays(evt.OccurredAt, 28);
        var page = await _values.ListAsync(
            v => v.KpiId == "K09"
                && v.Dimensions.SkuId == evt.SkuId
                && v.Dimensions.StoreId == evt.StoreId
                && days.Contains(v.Period),
            new PaginationParams(1, 100), ct);
        var total = page.Items.Sum(v =>
            v.Components.TryGetValue("unitsSold", out var units) ? units : 0m);
        return total / 28m;
    }
}
