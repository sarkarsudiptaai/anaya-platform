using Anaya.Reporting.Application.Repositories;
using Anaya.Reporting.Domain;
using Anaya.Shared.Kernel;
using MongoDB.Driver;

namespace Anaya.Reporting.Infrastructure.Repositories;

public sealed class KpiDefinitionRepository(ReportingDbContext db, ITenantProvider tenant)
    : MongoRepository<KpiDefinition>(db, tenant), IKpiDefinitionRepository
{
    public async Task<KpiDefinition?> GetByKpiIdAsync(string kpiId, CancellationToken ct = default)
    {
        var filter = Builders<KpiDefinition>.Filter.And(
            TenantFilter,
            Builders<KpiDefinition>.Filter.Eq(e => e.KpiId, kpiId));
        return await Collection.Find(filter).FirstOrDefaultAsync(ct);
    }
}

public sealed class ReportDefinitionRepository(ReportingDbContext db, ITenantProvider tenant)
    : MongoRepository<ReportDefinition>(db, tenant), IReportDefinitionRepository
{
    public async Task<ReportDefinition?> GetByReportIdAsync(string reportId, CancellationToken ct = default)
    {
        var filter = Builders<ReportDefinition>.Filter.And(
            TenantFilter,
            Builders<ReportDefinition>.Filter.Eq(e => e.ReportId, reportId));
        return await Collection.Find(filter).FirstOrDefaultAsync(ct);
    }
}

public sealed class KpiValueRepository(ReportingDbContext db, ITenantProvider tenant)
    : MongoRepository<KpiValue>(db, tenant), IKpiValueRepository
{
    public async Task<KpiValue?> GetByKeyAsync(string kpiId, string period, KpiDimensions dimensions,
        CancellationToken ct = default)
    {
        var filter = Builders<KpiValue>.Filter.And(
            TenantFilter,
            Builders<KpiValue>.Filter.Eq(e => e.KpiId, kpiId),
            Builders<KpiValue>.Filter.Eq(e => e.Period, period),
            Builders<KpiValue>.Filter.Eq(e => e.Dimensions, dimensions));
        return await Collection.Find(filter).FirstOrDefaultAsync(ct);
    }
}

public sealed class ReportSnapshotRepository(ReportingDbContext db, ITenantProvider tenant)
    : MongoRepository<ReportSnapshot>(db, tenant), IReportSnapshotRepository
{
    public async Task<ReportSnapshot?> GetByKeyAsync(string reportId, string period, KpiDimensions dimensions,
        CancellationToken ct = default)
    {
        var filter = Builders<ReportSnapshot>.Filter.And(
            TenantFilter,
            Builders<ReportSnapshot>.Filter.Eq(e => e.ReportId, reportId),
            Builders<ReportSnapshot>.Filter.Eq(e => e.Period, period),
            Builders<ReportSnapshot>.Filter.Eq(e => e.Dimensions, dimensions));
        return await Collection.Find(filter).FirstOrDefaultAsync(ct);
    }
}

public sealed class DashboardRepository(ReportingDbContext db, ITenantProvider tenant)
    : MongoRepository<Dashboard>(db, tenant), IDashboardRepository
{
}

public sealed class DashletRepository(ReportingDbContext db, ITenantProvider tenant)
    : MongoRepository<Dashlet>(db, tenant), IDashletRepository
{
    public async Task<IReadOnlyList<Dashlet>> ListByDashboardAsync(Guid dashboardId,
        CancellationToken ct = default)
    {
        var filter = Builders<Dashlet>.Filter.And(
            TenantFilter,
            Builders<Dashlet>.Filter.Eq(e => e.DashboardId, dashboardId));
        var items = await Collection.Find(filter)
            .Sort(Builders<Dashlet>.Sort
                .Ascending(e => e.Position.Y)
                .Ascending(e => e.Position.X)
                .Ascending("_id"))
            .ToListAsync(ct);
        return items;
    }
}

public sealed class TenantKpiDefinitionRepository(ReportingDbContext db, ITenantProvider tenant)
    : MongoRepository<TenantKpiDefinition>(db, tenant), ITenantKpiDefinitionRepository
{
    public async Task<TenantKpiDefinition?> GetByCodeAsync(string code, CancellationToken ct = default)
    {
        var filter = Builders<TenantKpiDefinition>.Filter.And(
            TenantFilter,
            Builders<TenantKpiDefinition>.Filter.Eq(e => e.Code, code.ToUpperInvariant()));
        return await Collection.Find(filter).FirstOrDefaultAsync(ct);
    }
}

public sealed class ReportScheduleRepository(ReportingDbContext db, ITenantProvider tenant)
    : MongoRepository<ReportSchedule>(db, tenant), IReportScheduleRepository
{
}
