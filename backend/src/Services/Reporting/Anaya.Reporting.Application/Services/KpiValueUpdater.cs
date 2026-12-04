using Anaya.Reporting.Application.Repositories;
using Anaya.Reporting.Domain;
using Anaya.Shared.Kernel;

namespace Anaya.Reporting.Application.Services;

/// <summary>
/// The shared engine every consumer uses to write <c>kpi_values</c>.
/// One method per update mode (see REPORTING_DESIGN_SPEC.md §2):
/// <see cref="AddDeltaAsync"/> adds deltas to components (ADDITIVE),
/// <see cref="SetComponentsAsync"/> replaces components outright
/// (SNAPSHOT / RECORDED). The value is derived from the components by
/// the D8 formula where they suffice, else it stays null — never computed
/// from an invented input. Every write also marks CURRENT report
/// snapshots stale when the value's KPI is one of the snapshot report's
/// KPIs and the dimensions overlap (the snapshot is CURRENT again only
/// when recomputed). The caller saves (the handler's
/// <see cref="IUnitOfWork"/> call); this service never saves.
/// </summary>
public sealed class KpiValueUpdater
{
    private readonly IKpiValueRepository _values;
    private readonly IReportSnapshotRepository _snapshots;
    private readonly IReportDefinitionRepository _reports;

    public KpiValueUpdater(IKpiValueRepository values, IReportSnapshotRepository snapshots,
        IReportDefinitionRepository reports)
    {
        _values = values;
        _snapshots = snapshots;
        _reports = reports;
    }

    /// <summary>
    /// ADDITIVE: adds <paramref name="deltas"/> to the row's components,
    /// creating the row when the (kpiId, period, dimensions) key is new.
    /// <paramref name="updateMode"/> labels how the row's value is to be
    /// read (ADDITIVE by default; RECORDED for inputs whose value stays
    /// null until a missing input arrives — the deltas still accumulate,
    /// only the mode label differs).
    /// </summary>
    public Task<Result<KpiValue>> AddDeltaAsync(Guid tenantId, string kpiId, string period,
        KpiDimensions dimensions, IReadOnlyDictionary<string, decimal> deltas,
        string eventId, CancellationToken ct = default,
        string updateMode = KpiValue.Additive) =>
        UpsertAsync(tenantId, kpiId, period, dimensions, updateMode, deltas,
            additive: true, eventId, ct);

    /// <summary>
    /// SNAPSHOT / RECORDED: replaces the row's components with
    /// <paramref name="components"/>, creating the row when the key is new.
    /// </summary>
    public Task<Result<KpiValue>> SetComponentsAsync(Guid tenantId, string kpiId, string period,
        KpiDimensions dimensions, string updateMode,
        IReadOnlyDictionary<string, decimal> components, string eventId,
        CancellationToken ct = default) =>
        UpsertAsync(tenantId, kpiId, period, dimensions, updateMode, components,
            additive: false, eventId, ct);

    /// <summary>
    /// Records that a source key (e.g. a customer id) contributed to a
    /// distinct-count component in this period. Returns true when the key
    /// is new — the caller then increments the count; false when already
    /// seen, so a redelivery never double-counts. Creates the row when the
    /// key is new.
    /// </summary>
    public async Task<Result<bool>> EnsureSeenAsync(Guid tenantId, string kpiId, string period,
        KpiDimensions dimensions, string key, string eventId, CancellationToken ct = default)
    {
        var row = await GetOrCreateAsync(tenantId, kpiId, period, dimensions,
            KpiValue.Additive, ct);
        if (row.IsFailure)
        {
            return Result<bool>.Failure(row.Error!);
        }

        var value = row.Value!;
        var isNew = value.AddSeenKey(key);
        if (isNew)
        {
            value.StampEvent(eventId);
            _values.Update(value);
            await MarkSnapshotsStaleAsync(tenantId, kpiId, period, dimensions, ct);
        }

        return Result<bool>.Success(isNew);
    }

    private async Task<Result<KpiValue>> UpsertAsync(Guid tenantId, string kpiId, string period,
        KpiDimensions dimensions, string updateMode,
        IReadOnlyDictionary<string, decimal> components, bool additive, string eventId,
        CancellationToken ct)
    {
        var row = await GetOrCreateAsync(tenantId, kpiId, period, dimensions, updateMode, ct);
        if (row.IsFailure)
        {
            return Result<KpiValue>.Failure(row.Error!);
        }

        var value = row.Value!;
        foreach (var (name, amount) in components)
        {
            if (additive)
            {
                value.AddToComponent(name, amount);
            }
            else
            {
                value.SetComponent(name, amount);
            }
        }

        value.StampEvent(eventId);
        _values.Update(value);
        await MarkSnapshotsStaleAsync(tenantId, kpiId, period, dimensions, ct);
        return Result<KpiValue>.Success(value);
    }

    private async Task<Result<KpiValue>> GetOrCreateAsync(Guid tenantId, string kpiId,
        string period, KpiDimensions dimensions, string updateMode, CancellationToken ct)
    {
        var existing = await _values.GetByKeyAsync(kpiId, period, dimensions, ct);
        if (existing is not null)
        {
            return Result<KpiValue>.Success(existing);
        }

        var created = KpiValue.Create(tenantId, kpiId, period, dimensions, updateMode);
        if (created.IsFailure)
        {
            return Result<KpiValue>.Failure(created.Error!);
        }

        _values.Add(created.Value!);
        return Result<KpiValue>.Success(created.Value!);
    }

    /// <summary>
    /// Marks CURRENT snapshots STALE when the snapshot's report lists the
    /// changed KPI and the snapshot's dimensions overlap the value's
    /// dimensions, for the same period. A STALE snapshot is CURRENT again
    /// only when recomputed (see RecomputeReportCommand).
    /// </summary>
    private async Task MarkSnapshotsStaleAsync(Guid tenantId, string kpiId, string period,
        KpiDimensions dimensions, CancellationToken ct)
    {
        var page = await _snapshots.ListAsync(
            s => s.Period == period && s.Status == ReportSnapshot.Current,
            new PaginationParams(1, 100), ct);
        foreach (var snapshot in page.Items)
        {
            var definition = await _reports.GetByReportIdAsync(snapshot.ReportId, ct);
            if (definition is null || !definition.KpiIds.Contains(kpiId))
            {
                continue;
            }

            if (!snapshot.Dimensions.Overlaps(dimensions))
            {
                continue;
            }

            snapshot.MarkStale();
            _snapshots.Update(snapshot);
        }
    }
}
