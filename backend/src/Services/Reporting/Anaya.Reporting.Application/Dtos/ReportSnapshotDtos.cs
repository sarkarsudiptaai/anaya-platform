using Anaya.Reporting.Domain;

namespace Anaya.Reporting.Application;

public sealed record RecomputeReportRequest(string ReportId, string Period,
    KpiDimensions Dimensions);

public sealed record ReportSnapshotResponse(Guid Id, string ReportId, string Period,
    Guid? StoreId, Guid? CategoryId, Guid? SkuId, Guid? CashierId, Guid? SupplierId,
    string? Channel, IReadOnlyDictionary<string, decimal?> Values,
    DateTimeOffset ComputedAt, string Status)
{
    public static ReportSnapshotResponse From(ReportSnapshot e) => new(e.Id, e.ReportId,
        e.Period, e.Dimensions.StoreId, e.Dimensions.CategoryId, e.Dimensions.SkuId,
        e.Dimensions.CashierId, e.Dimensions.SupplierId, e.Dimensions.Channel,
        e.Values, e.ComputedAt, e.Status);
}
