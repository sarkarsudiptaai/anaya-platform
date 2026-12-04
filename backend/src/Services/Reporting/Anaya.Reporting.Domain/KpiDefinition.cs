using Anaya.Shared.Kernel;

namespace Anaya.Reporting.Domain;

/// <summary>
/// One row of the D8 KPI catalog as data (collection
/// <c>kpi_definitions</c>, 52 docs, seeded per tenant — see
/// Application/Seed/CatalogSeed.cs). Read-only at runtime: definitions
/// are never created, updated or deleted through the API; the seed runs
/// once per tenant on first use and never overwrites. The formula is D8's
/// text; no formula is invented here. Owner and Priority are D8's workbook
/// columns, seeded verbatim (see CatalogSeed.cs).
/// </summary>
public sealed class KpiDefinition : IAuditable
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public string KpiId { get; private set; } = string.Empty;
    public string Domain { get; private set; } = string.Empty;
    public string Name { get; private set; } = string.Empty;
    public string Definition { get; private set; } = string.Empty;
    public string Formula { get; private set; } = string.Empty;
    public string Granularity { get; private set; } = string.Empty;
    public string Refresh { get; private set; } = string.Empty;
    public string? Owner { get; private set; }
    public string? Priority { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // Mongo driver.
    private KpiDefinition()
    {
    }

    private KpiDefinition(Guid tenantId, string kpiId, string domain, string name,
        string definition, string formula, string granularity, string refresh,
        string? owner, string? priority)
    {
        Id = Guid.NewGuid();
        TenantId = tenantId;
        KpiId = kpiId;
        Domain = domain;
        Name = name;
        Definition = definition;
        Formula = formula;
        Granularity = granularity;
        Refresh = refresh;
        Owner = owner;
        Priority = priority;
    }

    public static Result<KpiDefinition> Create(Guid tenantId, string kpiId, string domain,
        string name, string definition, string formula, string granularity,
        string refresh, string? owner, string? priority)
    {
        if (tenantId == Guid.Empty)
        {
            return Result<KpiDefinition>.Failure(Errors.Validation("TenantId is required."));
        }

        if (string.IsNullOrWhiteSpace(kpiId))
        {
            return Result<KpiDefinition>.Failure(Errors.Validation("KpiId is required."));
        }

        if (string.IsNullOrWhiteSpace(name))
        {
            return Result<KpiDefinition>.Failure(Errors.Validation("Name is required."));
        }

        if (string.IsNullOrWhiteSpace(formula))
        {
            return Result<KpiDefinition>.Failure(Errors.Validation("Formula is required."));
        }

        return Result<KpiDefinition>.Success(new KpiDefinition(tenantId, kpiId.Trim(),
            domain.Trim(), name.Trim(), definition.Trim(), formula.Trim(),
            granularity.Trim(), refresh.Trim(), owner, priority));
    }
}
