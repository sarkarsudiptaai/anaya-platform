using Anaya.Reporting.Application.Cqrs;
using Anaya.Reporting.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Reporting.Application.Queries.Dashboards;

/// <summary>One dashboard by id. Unknown id → 404.</summary>
public sealed record GetDashboardByIdQuery(Guid DashboardId)
    : IQuery<DashboardResponse>;

public sealed class GetDashboardByIdQueryValidator : AbstractValidator<GetDashboardByIdQuery>
{
    public GetDashboardByIdQueryValidator()
    {
        RuleFor(x => x.DashboardId).NotEqual(Guid.Empty);
    }
}

public sealed class GetDashboardByIdQueryHandler
    : IRequestHandler<GetDashboardByIdQuery, Result<DashboardResponse>>
{
    private readonly IDashboardRepository _dashboards;

    public GetDashboardByIdQueryHandler(IDashboardRepository dashboards)
    {
        _dashboards = dashboards;
    }

    public async Task<Result<DashboardResponse>> Handle(GetDashboardByIdQuery query,
        CancellationToken ct)
    {
        var dashboard = await _dashboards.GetByIdAsync(query.DashboardId, ct);
        if (dashboard is null)
        {
            return Result<DashboardResponse>.Failure(Errors.NotFound("Dashboard"));
        }

        return Result<DashboardResponse>.Success(DashboardResponse.From(dashboard));
    }
}
