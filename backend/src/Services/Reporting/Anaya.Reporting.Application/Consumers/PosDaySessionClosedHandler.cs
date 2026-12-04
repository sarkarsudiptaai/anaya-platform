using Anaya.Reporting.Application.Repositories;
using Anaya.Reporting.Application.Services;
using Anaya.Reporting.Domain;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;

namespace Anaya.Reporting.Application.Consumers;

/// <summary>
/// Consumer of PosDaySessionClosed: feeds the cash close. K38 records
/// the counted, expected and variance cash per store-day (RECORDED — the
/// rate stays null: cash sales are not in the close event). K40 records
/// the closed session count; the closed-with-exceptions flag is NOT fed
/// (no exception flag in the close event — a named gap, see KpiCoverage).
/// Idempotent via inbox_events: the event id is the day session id.
/// </summary>
public sealed class PosDaySessionClosedHandler
{
    private readonly IInboxStore _inbox;
    private readonly KpiValueUpdater _updater;
    private readonly IUnitOfWork _uow;

    public PosDaySessionClosedHandler(IInboxStore inbox, KpiValueUpdater updater,
        IUnitOfWork uow)
    {
        _inbox = inbox;
        _updater = updater;
        _uow = uow;
    }

    public async Task<Result> HandleAsync(PosDaySessionClosed evt, CancellationToken ct = default)
    {
        var eventId = $"PosDaySessionClosed:{evt.DaySessionId}";
        if (!await _inbox.TryRecordAsync(eventId, evt.TenantId, ct))
        {
            return Result.Success(); // redelivery: already processed
        }

        var day = PeriodKeys.Day(evt.OccurredAt);
        var store = KpiDimensions.ForStore(evt.StoreId);

        var cash = await _updater.AddDeltaAsync(evt.TenantId, "K38", day, store,
            new Dictionary<string, decimal>
            {
                ["countedCash"] = evt.ClosingCash,
                ["expectedCash"] = evt.ExpectedCash,
                ["variance"] = evt.Variance,
            }, eventId, ct, KpiValue.Recorded);
        if (cash.IsFailure)
        {
            return Result.Failure(cash.Error!);
        }

        var close = await _updater.AddDeltaAsync(evt.TenantId, "K40", day, store,
            new Dictionary<string, decimal> { ["closedSessions"] = 1m },
            eventId, ct, KpiValue.Recorded);
        if (close.IsFailure)
        {
            return Result.Failure(close.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result.Success();
    }
}
