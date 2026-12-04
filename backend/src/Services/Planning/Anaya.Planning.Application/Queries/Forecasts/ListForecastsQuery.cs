using Anaya.Planning.Application.Cqrs;
using Anaya.Planning.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Planning.Application.Queries.Forecasts;

/// <summary>
/// Paged forecast list, filterable by SKU, store and period.
/// </summary>
public sealed record ListForecastsQuery(PaginationParams Paging, Guid? SkuId,
    Guid? StoreId, string? Period)
    : IQuery<PagedResult<ForecastResponse>>;

public sealed class ListForecastsQueryValidator : AbstractValidator<ListForecastsQuery>
{
    public ListForecastsQueryValidator()
    {
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
    }
}

public sealed class ListForecastsQueryHandler
    : IRequestHandler<ListForecastsQuery, Result<PagedResult<ForecastResponse>>>
{
    private readonly IForecastRepository _forecasts;

    public ListForecastsQueryHandler(IForecastRepository forecasts)
    {
        _forecasts = forecasts;
    }

    public async Task<Result<PagedResult<ForecastResponse>>> Handle(
        ListForecastsQuery query, CancellationToken ct)
    {
        var page = await _forecasts.ListAsync(f =>
            (query.SkuId == null || f.SkuId == query.SkuId)
            && (query.StoreId == null || f.StoreId == query.StoreId)
            && (query.Period == null || f.Period == query.Period),
            query.Paging, ct);
        return Result<PagedResult<ForecastResponse>>.Success(
            new PagedResult<ForecastResponse>(
                page.Items.Select(ForecastResponse.From).ToList(),
                page.Page, page.PageSize, page.Total));
    }
}
