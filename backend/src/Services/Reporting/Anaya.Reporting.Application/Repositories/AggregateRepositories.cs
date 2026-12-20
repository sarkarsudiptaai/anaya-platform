using Anaya.Reporting.Domain;
using Anaya.Shared.Kernel;

namespace Anaya.Reporting.Application.Repositories;

public interface IKpiDefinitionRepository : IRepository<KpiDefinition>
{
    Task<KpiDefinition?> GetByKpiIdAsync(string kpiId, CancellationToken ct = default);
}

public interface IReportDefinitionRepository : IRepository<ReportDefinition>
{
    Task<ReportDefinition?> GetByReportIdAsync(string reportId, CancellationToken ct = default);
}

public interface IKpiValueRepository : IRepository<KpiValue>
{
    /// <summary>
    /// The value row for one (kpiId, period, dimensions) key, or null.
    /// The tenant comes from the ambient provider (the repository base
    /// enforces the tenant filter — see REPORTING_DESIGN_SPEC.md §5).
    /// </summary>
    Task<KpiValue?> GetByKeyAsync(string kpiId, string period, KpiDimensions dimensions,
        CancellationToken ct = default);
}

public interface IReportSnapshotRepository : IRepository<ReportSnapshot>
{
    /// <summary>The snapshot for one (reportId, period, dimensions) key, or null.</summary>
    Task<ReportSnapshot?> GetByKeyAsync(string reportId, string period, KpiDimensions dimensions,
        CancellationToken ct = default);
}

public interface IDashboardRepository : IRepository<Dashboard>
{
}

public interface IDashletRepository : IRepository<Dashlet>
{
    /// <summary>All dashlets of one dashboard, in position order (Y, then X, then Id).</summary>
    Task<IReadOnlyList<Dashlet>> ListByDashboardAsync(Guid dashboardId,
        CancellationToken ct = default);
}

public interface ITenantKpiDefinitionRepository : IRepository<TenantKpiDefinition>
{
    Task<TenantKpiDefinition?> GetByCodeAsync(string code, CancellationToken ct = default);
}

public interface IReportScheduleRepository : IRepository<ReportSchedule>
{
}
