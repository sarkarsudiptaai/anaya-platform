using Anaya.Reporting.Application.Repositories;
using Anaya.Reporting.Application.Services;
using Anaya.Reporting.Domain;
using Anaya.Shared.Kernel;

namespace Anaya.Reporting.Application.Engines;

// Slice 13 (S-E14.9–S-E14.12): named-KPI compute from real components with
// completeness (missing inputs named), coverage map, snapshot freshness,
// exactly-once rebuild check, report schedules as delivery intents
// (Integration sends in Slice 14; nothing sent, no vendor named).

public sealed record KpiComputeRequest(string KpiId,
    IReadOnlyDictionary<string, decimal> Components);
public sealed record ReportScheduleRequest(string ReportCode, string Cadence,
    string RecipientRole, string Channel, DateTimeOffset NextDueAt);

public sealed class ReportingEnginesService
{
    private readonly IKpiValueRepository _values;
    private readonly IReportSnapshotRepository _snapshots;
    private readonly IReportScheduleRepository _schedules;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public ReportingEnginesService(IKpiValueRepository values,
        IReportSnapshotRepository snapshots, IReportScheduleRepository schedules,
        IOutboxWriter outbox, ITenantProvider tenant)
    {
        _values = values; _snapshots = snapshots; _schedules = schedules;
        _outbox = outbox; _tenant = tenant;
    }

    /// <summary>Full D8 coverage: fed / partial / unfed with reasons.</summary>
    public object Coverage() => new
    {
        total = KpiCoverage.Notes.Count,
        fed = KpiCoverage.Notes.Count(x => x.Value.StartsWith("FED")),
        recorded = KpiCoverage.Notes.Count(x => x.Value.StartsWith("RECORDED")),
        unfed = KpiCoverage.Notes
            .Where(x => x.Value.StartsWith("NOT FED") || x.Value.StartsWith("OUT OF SCOPE"))
            .Select(x => new { kpi = x.Key, reason = x.Value }).ToList(),
        notes = KpiCoverage.Notes.Select(x => new { kpi = x.Key, note = x.Value }).ToList(),
    };

    /// <summary>Compute a named KPI from components; missing inputs named.</summary>
    public object Compute(KpiComputeRequest r)
    {
        var (value, missing) = KpiComputeEngine.Compute(r.KpiId, r.Components);
        return new
        {
            r.KpiId, value, complete = missing.Count == 0, missingComponents = missing,
            required = KpiComputeEngine.RequiredComponents(r.KpiId),
        };
    }

    /// <summary>Backfill/recompute (S-E14.10): re-derive stored KPI values
    /// from their components; report completeness per KPI.</summary>
    public async Task<object> RecomputeAsync(string period, CancellationToken ct)
    {
        var page = await _values.ListAsync(x => x.Period == period,
            new PaginationParams(1, 500), ct);
        var rows = page.Items.Select(v =>
        {
            var (value, missing) = KpiComputeEngine.Compute(v.KpiId, v.Components);
            return new
            {
                v.KpiId, storedValue = v.Value,
                derivedValue = value ?? KpiValueDerivation.Derive(v.KpiId, v.Components),
                missingComponents = missing,
            };
        }).ToList();
        return new { period, scanned = rows.Count, rows };
    }

    /// <summary>Stale-snapshot alerting (S-E14.10).</summary>
    public async Task<object> FreshnessAsync(int maxAgeHours, CancellationToken ct)
    {
        var page = await _snapshots.ListAsync(null, new PaginationParams(1, 500), ct);
        var now = DateTimeOffset.UtcNow;
        var rows = page.Items.Select(s => new
        {
            s.ReportId, s.Period, s.ComputedAt,
            stale = SnapshotFreshnessEngine.IsStale(s.ComputedAt, now, maxAgeHours),
            label = SnapshotFreshnessEngine.FreshnessLabel(s.ComputedAt, now, maxAgeHours),
        }).ToList();
        return new { maxAgeHours, staleCount = rows.Count(x => x.stale), rows };
    }

    /// <summary>Exactly-once rebuild check (S-E14.11): dedupe a replay batch
    /// by inbox key; duplicates never double-count.</summary>
    public object RebuildCheck(IReadOnlyList<string> eventIds, string eventType)
    {
        var deduped = ExactlyOnceEngine.Dedupe(eventIds,
            id => ExactlyOnceEngine.InboxKey(_tenant.TenantId, eventType, id));
        return new
        {
            received = eventIds.Count, applied = deduped.Count,
            duplicatesSkipped = eventIds.Count - deduped.Count,
        };
    }

    public async Task<Result<object>> CreateScheduleAsync(ReportScheduleRequest r,
        CancellationToken ct)
    {
        var created = ReportSchedule.Create(r.ReportCode, r.Cadence, r.RecipientRole,
            r.Channel, r.NextDueAt);
        if (created.IsFailure) return Result<object>.Failure(created.Error!);
        created.Value!.TenantId = _tenant.TenantId;
        _schedules.Add(created.Value);
        await Task.CompletedTask;
        return Result<object>.Success(ScheduleView(created.Value));
    }

    public async Task<IReadOnlyList<object>> ListSchedulesAsync(CancellationToken ct)
    {
        var page = await _schedules.ListAsync(null, new PaginationParams(1, 200), ct);
        return page.Items.Select(x => (object)ScheduleView(x)).ToList();
    }

    /// <summary>Due schedules record a PENDING delivery intent + outbox for
    /// Integration (Slice 14). Nothing is sent in Slice 13.</summary>
    public async Task<object> RunDueSchedulesAsync(CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var page = await _schedules.ListAsync(x => x.IsActive,
            new PaginationParams(1, 200), ct);
        var due = page.Items.Where(x => x.IsDue(now)).ToList();
        foreach (var schedule in due)
        {
            var status = schedule.RecordIntentAndAdvance();
            _schedules.Update(schedule);
            await _outbox.AddAsync("ReportSchedule", schedule.Id,
                "ReportDeliveryIntentRecorded",
                new
                {
                    TenantId = _tenant.TenantId, ScheduleId = schedule.Id,
                    schedule.ReportCode, schedule.RecipientRole, schedule.Channel,
                    IntentStatus = status, OccurredAt = now,
                }, ct);
        }
        return new { due = due.Count, intentStatus = ReportSchedule.PendingIntent };
    }

    /// <summary>Slice A: stop a schedule (run-due only takes IsActive).</summary>
    public async Task<Result<object>> DeactivateScheduleAsync(Guid id, CancellationToken ct)
    {
        var schedule = await _schedules.GetByIdAsync(id, ct);
        if (schedule is null)
            return Result<object>.Failure(Errors.NotFound("Report schedule not found."));
        var r = schedule.Deactivate();
        if (r.IsFailure) return Result<object>.Failure(r.Error!);
        _schedules.Update(schedule);
        return Result<object>.Success(ScheduleView(schedule));
    }

    public async Task<Result<object>> ReactivateScheduleAsync(Guid id,
        DateTimeOffset? nextDueAt, CancellationToken ct)
    {
        var schedule = await _schedules.GetByIdAsync(id, ct);
        if (schedule is null)
            return Result<object>.Failure(Errors.NotFound("Report schedule not found."));
        var r = schedule.Reactivate(nextDueAt ?? DateTimeOffset.UtcNow.AddDays(1));
        if (r.IsFailure) return Result<object>.Failure(r.Error!);
        _schedules.Update(schedule);
        return Result<object>.Success(ScheduleView(schedule));
    }

    private static object ScheduleView(ReportSchedule s) => new
    {
        s.Id, s.ReportCode, s.Cadence, s.RecipientRole, s.Channel, s.NextDueAt,
        s.LastIntentStatus, s.IsActive,
    };
}
