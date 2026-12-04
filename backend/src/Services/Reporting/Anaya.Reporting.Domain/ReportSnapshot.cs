using Anaya.Shared.Kernel;

namespace Anaya.Reporting.Domain;

/// <summary>
/// A computed report instance (collection <c>report_snapshots</c>): the
/// values of one report's KPIs for one period and dimension cut, as they
/// stood when last computed. <see cref="Values"/> maps kpiId → value; a
/// KPI with no value row at the snapshot's own dimension level reads
/// null (a snapshot never aggregates across dimension levels — per-SKU
/// rows feed dashlets that query kpi_values directly). A snapshot whose
/// inputs changed since it was computed is STALE until recomputed (the
/// consumers mark it so through the shared updater). Snapshots are
/// history: never deleted by the API; a recompute overwrites.
/// </summary>
public sealed class ReportSnapshot : IAuditable
{
    public const string Current = "CURRENT";
    public const string Stale = "STALE";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public string ReportId { get; private set; } = string.Empty;
    public string Period { get; private set; } = string.Empty;
    public KpiDimensions Dimensions { get; private set; } = KpiDimensions.Empty;
    public Dictionary<string, decimal?> Values { get; private set; } = new();
    public DateTimeOffset ComputedAt { get; private set; }
    public string Status { get; private set; } = Current;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // Mongo driver.
    private ReportSnapshot()
    {
    }

    private ReportSnapshot(Guid tenantId, string reportId, string period,
        KpiDimensions dimensions, Dictionary<string, decimal?> values, DateTimeOffset computedAt)
    {
        Id = Guid.NewGuid();
        TenantId = tenantId;
        ReportId = reportId;
        Period = period;
        Dimensions = dimensions;
        Values = values;
        ComputedAt = computedAt;
    }

    public static Result<ReportSnapshot> Create(Guid tenantId, string reportId, string period,
        KpiDimensions dimensions, Dictionary<string, decimal?> values, DateTimeOffset computedAt)
    {
        if (tenantId == Guid.Empty)
        {
            return Result<ReportSnapshot>.Failure(Errors.Validation("TenantId is required."));
        }

        if (string.IsNullOrWhiteSpace(reportId))
        {
            return Result<ReportSnapshot>.Failure(Errors.Validation("ReportId is required."));
        }

        if (string.IsNullOrWhiteSpace(period))
        {
            return Result<ReportSnapshot>.Failure(Errors.Validation("Period is required."));
        }

        return Result<ReportSnapshot>.Success(new ReportSnapshot(tenantId, reportId.Trim(),
            period.Trim(), dimensions, values, computedAt));
    }

    /// <summary>Marks the snapshot STALE: an input changed since it was computed.</summary>
    public void MarkStale()
    {
        Status = Stale;
    }

    /// <summary>Refreshes the snapshot with freshly read values; CURRENT again.</summary>
    public void Refresh(Dictionary<string, decimal?> values, DateTimeOffset computedAt)
    {
        Values = values;
        ComputedAt = computedAt;
        Status = Current;
    }
}
