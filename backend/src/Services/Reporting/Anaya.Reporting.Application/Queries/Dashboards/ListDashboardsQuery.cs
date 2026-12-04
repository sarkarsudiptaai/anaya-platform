using Anaya.Reporting.Application.Cqrs;
using Anaya.Reporting.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Reporting.Application.Queries.Dashboards;

/// <summary>Paged dashboard list, filterable by owner type and owner id.</summary>
public sealed record ListDashboardsQuery(PaginationParams Paging, string? OwnerType,
    string? OwnerId)
    : IQuery<PagedResult<DashboardResponse>>;

public sealed class ListDashboardsQueryValidator : AbstractValidator<ListDashboardsQuery>
{
    public ListDashboardsQueryValidator()
    {
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
        RuleFor(x => x.OwnerType).Must(t => t is null
                or Domain.Dashboard.Role or Domain.Dashboard.User)
            .WithMessage("OwnerType must be ROLE or USER.");
    }
}

public sealed class ListDashboardsQueryHandler
    : IRequestHandler<ListDashboardsQuery, Result<PagedResult<DashboardResponse>>>
{
    private readonly IDashboardRepository _dashboards;

    public ListDashboardsQueryHandler(IDashboardRepository dashboards)
    {
        _dashboards = dashboards;
    }

    public async Task<Result<PagedResult<DashboardResponse>>> Handle(ListDashboardsQuery query,
        CancellationToken ct)
    {
        var page = await _dashboards.ListAsync(
            d => (query.OwnerType == null || d.OwnerType == query.OwnerType)
                && (query.OwnerId == null || d.OwnerId == query.OwnerId),
            query.Paging, ct);
        return Result<PagedResult<DashboardResponse>>.Success(
            new PagedResult<DashboardResponse>(
                page.Items.Select(DashboardResponse.From).ToList(),
                page.Page, page.PageSize, page.Total));
    }
}
