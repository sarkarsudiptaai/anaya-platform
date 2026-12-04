using Anaya.Reporting.Application.Repositories;
using Anaya.Reporting.Application.Services;
using Anaya.Reporting.Domain;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;

namespace Anaya.Reporting.Application.Consumers;

/// <summary>
/// Consumer of ReturnReceived and ReturnRefunded: feeds the returns
/// core. K31 records unitsReturned per SKU/store/week (the return value
/// stays null — no prices in the return event). K32 records per-condition
/// return counts (the reason mix stays null — no reason code in the
/// return event). K33 records refundedAmount per store/day (the pending
/// ageing stays null — pending refund state is not in the events).
/// Idempotent via inbox_events: the event id is the return id for a
/// receipt and the refund id for a refund.
/// </summary>
public sealed class ReturnsHandler
{
    private readonly IInboxStore _inbox;
    private readonly KpiValueUpdater _updater;
    private readonly IUnitOfWork _uow;

    public ReturnsHandler(IInboxStore inbox, KpiValueUpdater updater, IUnitOfWork uow)
    {
        _inbox = inbox;
        _updater = updater;
        _uow = uow;
    }

    public async Task<Result> HandleAsync(ReturnReceived evt, CancellationToken ct = default)
    {
        var eventId = $"ReturnReceived:{evt.ReturnId}";
        if (!await _inbox.TryRecordAsync(eventId, evt.TenantId, ct))
        {
            return Result.Success(); // redelivery: already processed
        }

        var week = PeriodKeys.Week(evt.OccurredAt);
        var month = PeriodKeys.Month(evt.OccurredAt);

        foreach (var line in evt.Lines)
        {
            var dims = evt.StoreId is not null
                ? KpiDimensions.ForSkuInStore(line.SkuId, evt.StoreId.Value)
                : new KpiDimensions(null, null, line.SkuId, null, null, null);

            var rate = await _updater.AddDeltaAsync(evt.TenantId, "K31", week, dims,
                new Dictionary<string, decimal> { ["unitsReturned"] = line.QtyReturned },
                eventId, ct, KpiValue.Recorded);
            if (rate.IsFailure)
            {
                return Result.Failure(rate.Error!);
            }

            var conditionDims = evt.StoreId is not null
                ? KpiDimensions.ForStore(evt.StoreId.Value)
                : KpiDimensions.Empty;
            var condition = await _updater.AddDeltaAsync(evt.TenantId, "K32", month,
                conditionDims,
                new Dictionary<string, decimal>
                {
                    [$"condition_{line.Condition.ToLowerInvariant()}"] = line.QtyReturned,
                }, eventId, ct, KpiValue.Recorded);
            if (condition.IsFailure)
            {
                return Result.Failure(condition.Error!);
            }
        }

        await _uow.SaveChangesAsync(ct);
        return Result.Success();
    }

    public async Task<Result> HandleAsync(ReturnRefunded evt, CancellationToken ct = default)
    {
        var eventId = $"ReturnRefunded:{evt.RefundId}";
        if (!await _inbox.TryRecordAsync(eventId, evt.TenantId, ct))
        {
            return Result.Success(); // redelivery: already processed
        }

        var day = PeriodKeys.Day(evt.OccurredAt);
        var dims = evt.StoreId is not null
            ? KpiDimensions.ForStore(evt.StoreId.Value)
            : KpiDimensions.Empty;

        var ageing = await _updater.AddDeltaAsync(evt.TenantId, "K33", day, dims,
            new Dictionary<string, decimal> { ["refundedAmount"] = evt.Amount },
            eventId, ct, KpiValue.Recorded);
        if (ageing.IsFailure)
        {
            return Result.Failure(ageing.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result.Success();
    }
}
