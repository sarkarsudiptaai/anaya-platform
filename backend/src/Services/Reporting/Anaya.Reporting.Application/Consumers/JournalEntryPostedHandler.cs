using Anaya.Reporting.Application.Repositories;
using Anaya.Reporting.Application.Services;
using Anaya.Reporting.Domain;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;

namespace Anaya.Reporting.Application.Consumers;

/// <summary>
/// Consumer of JournalEntryPosted: records the money inputs for the
/// margin and contribution KPIs. K06/K07/K39 each record totalDebit,
/// totalCredit and journalCount per month (RECORDED — the values stay
/// null: COGS and the valuation are not computed here, and the direct
/// store costs and allocated costs are not in the journal event). The
/// event carries no GL account breakdown, so no account attribution is
/// recorded — a journal total is a journal total. Idempotent via
/// inbox_events: the event id is the journal entry id.
/// </summary>
public sealed class JournalEntryPostedHandler
{
    private readonly IInboxStore _inbox;
    private readonly KpiValueUpdater _updater;
    private readonly IUnitOfWork _uow;

    public JournalEntryPostedHandler(IInboxStore inbox, KpiValueUpdater updater,
        IUnitOfWork uow)
    {
        _inbox = inbox;
        _updater = updater;
        _uow = uow;
    }

    public async Task<Result> HandleAsync(JournalEntryPosted evt, CancellationToken ct = default)
    {
        var eventId = $"JournalEntryPosted:{evt.JournalEntryId}";
        if (!await _inbox.TryRecordAsync(eventId, evt.TenantId, ct))
        {
            return Result.Success(); // redelivery: already processed
        }

        var month = PeriodKeys.Month(evt.OccurredAt);
        var components = new Dictionary<string, decimal>
        {
            ["totalDebit"] = evt.TotalDebit,
            ["totalCredit"] = evt.TotalCredit,
            ["journalCount"] = 1m,
        };

        foreach (var kpiId in new[] { "K06", "K07", "K39" })
        {
            var r = await _updater.AddDeltaAsync(evt.TenantId, kpiId, month,
                KpiDimensions.Empty, components, eventId, ct, KpiValue.Recorded);
            if (r.IsFailure)
            {
                return Result.Failure(r.Error!);
            }
        }

        await _uow.SaveChangesAsync(ct);
        return Result.Success();
    }
}
