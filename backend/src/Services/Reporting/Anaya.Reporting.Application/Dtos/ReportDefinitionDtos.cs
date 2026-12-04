using Anaya.Reporting.Domain;

namespace Anaya.Reporting.Application;

public sealed record ReportDefinitionResponse(string ReportId, string Name, string? Purpose,
    IReadOnlyList<string> KpiIds, string Granularity, string Refresh, string Owner)
{
    public static ReportDefinitionResponse From(ReportDefinition e) => new(e.ReportId,
        e.Name, e.Purpose, e.KpiIds, e.Granularity, e.Refresh, e.Owner);
}
