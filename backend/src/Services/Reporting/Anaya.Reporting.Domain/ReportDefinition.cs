using Anaya.Shared.Kernel;

namespace Anaya.Reporting.Domain;

/// <summary>
/// One row of the D8 report catalog as data (collection
/// <c>report_definitions</c>, 24 docs, seeded per tenant — see
/// Application/Seed/CatalogSeed.cs). Read-only at runtime, like
/// <see cref="KpiDefinition"/>: never created, updated or deleted through
/// the API. Purpose is D8's 'Purpose / Audience' column, seeded verbatim
/// (see CatalogSeed.cs).
/// </summary>
public sealed class ReportDefinition : IAuditable
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public string ReportId { get; private set; } = string.Empty;
    public string Name { get; private set; } = string.Empty;
    public string? Purpose { get; private set; }
    public IReadOnlyList<string> KpiIds { get; private set; } = Array.Empty<string>();
    public string Granularity { get; private set; } = string.Empty;
    public string Refresh { get; private set; } = string.Empty;
    public string Owner { get; private set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // Mongo driver.
    private ReportDefinition()
    {
    }

    private ReportDefinition(Guid tenantId, string reportId, string name, string? purpose,
        IReadOnlyList<string> kpiIds, string granularity, string refresh, string owner)
    {
        Id = Guid.NewGuid();
        TenantId = tenantId;
        ReportId = reportId;
        Name = name;
        Purpose = purpose;
        KpiIds = kpiIds;
        Granularity = granularity;
        Refresh = refresh;
        Owner = owner;
    }

    public static Result<ReportDefinition> Create(Guid tenantId, string reportId, string name,
        string? purpose, IReadOnlyList<string> kpiIds, string granularity,
        string refresh, string owner)
    {
        if (tenantId == Guid.Empty)
        {
            return Result<ReportDefinition>.Failure(Errors.Validation("TenantId is required."));
        }

        if (string.IsNullOrWhiteSpace(reportId))
        {
            return Result<ReportDefinition>.Failure(Errors.Validation("ReportId is required."));
        }

        if (string.IsNullOrWhiteSpace(name))
        {
            return Result<ReportDefinition>.Failure(Errors.Validation("Name is required."));
        }

        if (kpiIds.Count == 0)
        {
            return Result<ReportDefinition>.Failure(Errors.Validation(
                "A report definition lists at least one KPI."));
        }

        return Result<ReportDefinition>.Success(new ReportDefinition(tenantId, reportId.Trim(),
            name.Trim(), purpose, kpiIds, granularity.Trim(), refresh.Trim(), owner.Trim()));
    }
}
