using Anaya.Reporting.Application.Repositories;
using Anaya.Reporting.Application.Services;
using Anaya.Reporting.Domain;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;

namespace Anaya.Reporting.Application.Consumers;

/// <summary>
/// Consumer of ForecastEvaluated: records the K47 measures as stated —
/// WAPE and Bias per SKU/store/forecast-period (RECORDED). The value is
/// WAPE (the D8 headline measure); Bias rides along as a component. No
/// computation is invented: the evaluation carries the numbers, this
/// service records them. The period is the event's own forecast period
/// string, verbatim. Idempotent via inbox_events: the event id is the
/// forecast evaluation id.
/// </summary>
public sealed class ForecastEvaluatedHandler
{
    private readonly IInboxStore _inbox;
    private readonly KpiValueUpdater _updater;
    private readonly IUnitOfWork _uow;

    public ForecastEvaluatedHandler(IInboxStore inbox, KpiValueUpdater updater,
        IUnitOfWork uow)
    {
        _inbox = inbox;
        _updater = updater;
        _uow = uow;
    }

    public async Task<Result> HandleAsync(ForecastEvaluated evt, CancellationToken ct = default)
    {
        var eventId = $"ForecastEvaluated:{evt.ForecastEvaluationId}";
        if (!await _inbox.TryRecordAsync(eventId, evt.TenantId, ct))
        {
            return Result.Success(); // redelivery: already processed
        }

        var recorded = await _updater.SetComponentsAsync(evt.TenantId, "K47", evt.Period,
            KpiDimensions.ForSkuInStore(evt.SkuId, evt.StoreId), KpiValue.Recorded,
            new Dictionary<string, decimal>
            {
                ["wape"] = evt.Wape,
                ["bias"] = evt.Bias,
            }, eventId, ct);
        if (recorded.IsFailure)
        {
            return Result.Failure(recorded.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result.Success();
    }
}
