using Anaya.Reporting.Application.Cqrs;
using Anaya.Reporting.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Reporting.Application.Queries.Dashboards;

/// <summary>
/// One call returning a dashboard and its dashlets in position order —
/// the dashlet UX's single fetch. Unknown dashboard → 404.
/// </summary>
public sealed record GetDashboardWithDashletsQuery(Guid DashboardId)
    : IQuery<DashboardWithDashletsResponse>;

public sealed class GetDashboardWithDashletsQueryValidator : AbstractValidator<GetDashboardWithDashletsQuery>
{
    public GetDashboardWithDashletsQueryValidator()
    {
        RuleFor(x => x.DashboardId).NotEqual(Guid.Empty);
    }
}

public sealed class GetDashboardWithDashletsQueryHandler
    : IRequestHandler<GetDashboardWithDashletsQuery, Result<DashboardWithDashletsResponse>>
{
    private readonly IDashboardRepository _dashboards;
    private readonly IDashletRepository _dashlets;

    public GetDashboardWithDashletsQueryHandler(IDashboardRepository dashboards,
        IDashletRepository dashlets)
    {
        _dashboards = dashboards;
        _dashlets = dashlets;
    }

    public async Task<Result<DashboardWithDashletsResponse>> Handle(
        GetDashboardWithDashletsQuery query, CancellationToken ct)
    {
        var dashboard = await _dashboards.GetByIdAsync(query.DashboardId, ct);
        if (dashboard is null)
        {
            return Result<DashboardWithDashletsResponse>.Failure(Errors.NotFound("Dashboard"));
        }

        var tiles = await _dashlets.ListByDashboardAsync(query.DashboardId, ct);
        return Result<DashboardWithDashletsResponse>.Success(new DashboardWithDashletsResponse(
            DashboardResponse.From(dashboard),
            tiles.Select(DashletResponse.From).ToList()));
    }
}
