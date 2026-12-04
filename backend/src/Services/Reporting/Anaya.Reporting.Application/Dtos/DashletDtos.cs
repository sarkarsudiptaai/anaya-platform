using Anaya.Reporting.Domain;

namespace Anaya.Reporting.Application;

public sealed record AddDashletRequest(string Title, string ChartType,
    IReadOnlyList<string> KpiIds, string? ReportId, KpiDimensions Dimensions,
    string? Filters, DashletPosition Position);

public sealed record UpdateDashletRequest(string Title, string ChartType,
    IReadOnlyList<string> KpiIds, string? ReportId, KpiDimensions Dimensions,
    string? Filters, DashletPosition Position);

public sealed record DashletResponse(Guid Id, Guid DashboardId, string Title,
    string ChartType, IReadOnlyList<string> KpiIds, string? ReportId,
    Guid? StoreId, Guid? CategoryId, Guid? SkuId, Guid? CashierId, Guid? SupplierId,
    string? Channel, string? Filters, int X, int Y, int W, int H,
    Guid? CreatedBy)
{
    public static DashletResponse From(Dashlet e) => new(e.Id, e.DashboardId, e.Title,
        e.ChartType, e.KpiIds, e.ReportId, e.Dimensions.StoreId,
        e.Dimensions.CategoryId, e.Dimensions.SkuId, e.Dimensions.CashierId,
        e.Dimensions.SupplierId, e.Dimensions.Channel, e.Filters,
        e.Position.X, e.Position.Y, e.Position.W, e.Position.H, e.CreatedBy);
}

public sealed record DashboardWithDashletsResponse(DashboardResponse Dashboard,
    IReadOnlyList<DashletResponse> Dashlets);
