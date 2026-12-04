using Anaya.Reporting.Application.Repositories;
using Anaya.Reporting.Application.Seed;
using Anaya.Reporting.Domain;
using Anaya.Shared.Kernel;

namespace Anaya.Reporting.Application.Services;

/// <summary>
/// Seeds the D8 catalog (52 KPI definitions + 24 report definitions)
/// into a tenant's collections, once, on first use. The seed never
/// overwrites: if any KPI definition already exists for the tenant, the
/// tenant is seeded and the call is a no-op. Definitions are read-only
/// at runtime — the seed is the only writer.
/// </summary>
public sealed class DefinitionSeeder
{
    private readonly IKpiDefinitionRepository _kpis;
    private readonly IReportDefinitionRepository _reports;
    private readonly IUnitOfWork _uow;

    public DefinitionSeeder(IKpiDefinitionRepository kpis, IReportDefinitionRepository reports,
        IUnitOfWork uow)
    {
        _kpis = kpis;
        _reports = reports;
        _uow = uow;
    }

    public async Task<Result> EnsureSeededAsync(Guid tenantId, CancellationToken ct = default)
    {
        if (await _kpis.ExistsAsync(_ => true, ct))
        {
            return Result.Success(); // already seeded for this tenant
        }

        foreach (var row in CatalogSeed.KpiDefinitions)
        {
            var created = KpiDefinition.Create(tenantId, row.KpiId, row.Domain, row.Name,
                row.Definition, row.Formula, row.Granularity, row.Refresh, row.Owner, row.Priority);
            if (created.IsFailure)
            {
                return Result.Failure(created.Error!);
            }

            _kpis.Add(created.Value!);
        }

        foreach (var row in CatalogSeed.ReportDefinitions)
        {
            var created = ReportDefinition.Create(tenantId, row.ReportId, row.Name, row.Purpose,
                row.KpiIds, row.Granularity, row.Refresh, row.Owner);
            if (created.IsFailure)
            {
                return Result.Failure(created.Error!);
            }

            _reports.Add(created.Value!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result.Success();
    }
}
