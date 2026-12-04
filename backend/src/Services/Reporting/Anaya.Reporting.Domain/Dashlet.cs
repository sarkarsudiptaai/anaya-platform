using Anaya.Shared.Kernel;

namespace Anaya.Reporting.Domain;

/// <summary>
/// One tile on a dashboard (collection <c>dashlets</c>). A dashlet shows
/// either a set of KPIs (<see cref="KpiIds"/>) or one report
/// (<see cref="ReportId"/>) — never both, never neither. <see cref="Filters"/>
/// is raw JSON the caller owns; the Domain never parses it. Position is a
/// grid cell: X/Y are the top-left cell, W/H the span. Dashlets delete
/// freely, under the same ownership rule as their dashboard.
/// </summary>
public sealed class Dashlet : IAuditable
{
    public const string KpiCard = "KPI_CARD";
    public const string Line = "LINE";
    public const string Bar = "BAR";
    public const string Pie = "PIE";
    public const string Table = "TABLE";
    public const string Gauge = "GAUGE";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid DashboardId { get; private set; }
    public string Title { get; private set; } = string.Empty;
    public string ChartType { get; private set; } = KpiCard;
    public IReadOnlyList<string> KpiIds { get; private set; } = Array.Empty<string>();
    public string? ReportId { get; private set; }
    public KpiDimensions Dimensions { get; private set; } = KpiDimensions.Empty;
    public string? Filters { get; private set; }
    public DashletPosition Position { get; private set; } = new(0, 0, 1, 1);
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // Mongo driver.
    private Dashlet()
    {
    }

    private Dashlet(Guid tenantId, Guid dashboardId, string title, string chartType,
        IReadOnlyList<string> kpiIds, string? reportId, KpiDimensions dimensions,
        string? filters, DashletPosition position, Guid? createdBy)
    {
        Id = Guid.NewGuid();
        TenantId = tenantId;
        DashboardId = dashboardId;
        Title = title;
        ChartType = chartType;
        KpiIds = kpiIds;
        ReportId = reportId;
        Dimensions = dimensions;
        Filters = filters;
        Position = position;
        CreatedBy = createdBy;
    }

    public static Result<Dashlet> Create(Guid tenantId, Guid dashboardId, string title,
        string chartType, IReadOnlyList<string> kpiIds, string? reportId,
        KpiDimensions dimensions, string? filters, DashletPosition position,
        Guid? createdBy)
    {
        if (tenantId == Guid.Empty)
        {
            return Result<Dashlet>.Failure(Errors.Validation("TenantId is required."));
        }

        if (dashboardId == Guid.Empty)
        {
            return Result<Dashlet>.Failure(Errors.Validation("DashboardId is required."));
        }

        if (string.IsNullOrWhiteSpace(title))
        {
            return Result<Dashlet>.Failure(Errors.Validation("Title is required."));
        }

        if (chartType is not KpiCard and not Line and not Bar and not Pie
            and not Table and not Gauge)
        {
            return Result<Dashlet>.Failure(Errors.Validation(
                "ChartType must be KPI_CARD, LINE, BAR, PIE, TABLE or GAUGE."));
        }

        var source = ValidateSource(kpiIds, reportId);
        if (source.IsFailure)
        {
            return Result<Dashlet>.Failure(source.Error!);
        }

        if (position.X < 0 || position.Y < 0 || position.W < 1 || position.H < 1)
        {
            return Result<Dashlet>.Failure(Errors.Validation(
                "Position must have X/Y >= 0 and W/H >= 1."));
        }

        return Result<Dashlet>.Success(new Dashlet(tenantId, dashboardId, title.Trim(),
            chartType, kpiIds, reportId, dimensions, filters, position, createdBy));
    }

    public Result Update(string title, string chartType, IReadOnlyList<string> kpiIds,
        string? reportId, KpiDimensions dimensions, string? filters,
        DashletPosition position)
    {
        if (string.IsNullOrWhiteSpace(title))
        {
            return Result.Failure(Errors.Validation("Title is required."));
        }

        if (chartType is not KpiCard and not Line and not Bar and not Pie
            and not Table and not Gauge)
        {
            return Result.Failure(Errors.Validation(
                "ChartType must be KPI_CARD, LINE, BAR, PIE, TABLE or GAUGE."));
        }

        var source = ValidateSource(kpiIds, reportId);
        if (source.IsFailure)
        {
            return source;
        }

        if (position.X < 0 || position.Y < 0 || position.W < 1 || position.H < 1)
        {
            return Result.Failure(Errors.Validation(
                "Position must have X/Y >= 0 and W/H >= 1."));
        }

        Title = title.Trim();
        ChartType = chartType;
        KpiIds = kpiIds;
        ReportId = reportId;
        Dimensions = dimensions;
        Filters = filters;
        Position = position;
        return Result.Success();
    }

    /// <summary>Moves the tile to a new grid cell (the reorder operation).</summary>
    public Result Move(DashletPosition position)
    {
        if (position.X < 0 || position.Y < 0 || position.W < 1 || position.H < 1)
        {
            return Result.Failure(Errors.Validation(
                "Position must have X/Y >= 0 and W/H >= 1."));
        }

        Position = position;
        return Result.Success();
    }

    private static Result ValidateSource(IReadOnlyList<string> kpiIds, string? reportId)
    {
        var hasKpis = kpiIds.Count > 0;
        var hasReport = !string.IsNullOrWhiteSpace(reportId);
        if (hasKpis == hasReport)
        {
            return Result.Failure(Errors.Validation(
                "A dashlet shows either KPIs (kpiIds) or one report (reportId), never both and never neither."));
        }

        return Result.Success();
    }
}

/// <summary>A dashlet's grid cell: X/Y are the top-left cell, W/H the span.</summary>
public sealed record DashletPosition(int X, int Y, int W, int H);
