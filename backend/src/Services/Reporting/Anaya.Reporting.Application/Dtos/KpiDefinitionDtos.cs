using Anaya.Reporting.Domain;

namespace Anaya.Reporting.Application;

public sealed record KpiDefinitionResponse(string KpiId, string Domain, string Name,
    string Definition, string Formula, string Granularity, string Refresh,
    string? Owner, string? Priority)
{
    public static KpiDefinitionResponse From(KpiDefinition e) => new(e.KpiId, e.Domain,
        e.Name, e.Definition, e.Formula, e.Granularity, e.Refresh, e.Owner, e.Priority);
}
