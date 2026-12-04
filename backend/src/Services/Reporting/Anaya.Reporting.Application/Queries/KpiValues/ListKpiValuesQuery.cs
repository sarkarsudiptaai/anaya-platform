using Anaya.Reporting.Application.Cqrs;
using Anaya.Reporting.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Reporting.Application.Queries.KpiValues;

/// <summary>Paged KPI value list, filterable by KPI and period.</summary>
public sealed record ListKpiValuesQuery(PaginationParams Paging, string? KpiId, string? Period)
    : IQuery<PagedResult<KpiValueResponse>>;

public sealed class ListKpiValuesQueryValidator : AbstractValidator<ListKpiValuesQuery>
{
    public ListKpiValuesQueryValidator()
    {
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
    }
}

public sealed class ListKpiValuesQueryHandler
    : IRequestHandler<ListKpiValuesQuery, Result<PagedResult<KpiValueResponse>>>
{
    private readonly IKpiValueRepository _values;

    public ListKpiValuesQueryHandler(IKpiValueRepository values)
    {
        _values = values;
    }

    public async Task<Result<PagedResult<KpiValueResponse>>> Handle(ListKpiValuesQuery query,
        CancellationToken ct)
    {
        var page = await _values.ListAsync(
            v => (query.KpiId == null || v.KpiId == query.KpiId)
                && (query.Period == null || v.Period == query.Period),
            query.Paging, ct);
        return Result<PagedResult<KpiValueResponse>>.Success(
            new PagedResult<KpiValueResponse>(
                page.Items.Select(KpiValueResponse.From).ToList(),
                page.Page, page.PageSize, page.Total));
    }
}
