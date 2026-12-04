using Anaya.Planning.Application.Cqrs;
using Anaya.Planning.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Planning.Application.Queries.ForecastEvaluations;

/// <summary>
/// Paged forecast-evaluation list, filterable by forecast.
/// </summary>
public sealed record ListForecastEvaluationsQuery(PaginationParams Paging,
    Guid? ForecastId)
    : IQuery<PagedResult<ForecastEvaluationResponse>>;

public sealed class ListForecastEvaluationsQueryValidator
    : AbstractValidator<ListForecastEvaluationsQuery>
{
    public ListForecastEvaluationsQueryValidator()
    {
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
    }
}

public sealed class ListForecastEvaluationsQueryHandler
    : IRequestHandler<ListForecastEvaluationsQuery,
        Result<PagedResult<ForecastEvaluationResponse>>>
{
    private readonly IForecastEvaluationRepository _evaluations;

    public ListForecastEvaluationsQueryHandler(
        IForecastEvaluationRepository evaluations)
    {
        _evaluations = evaluations;
    }

    public async Task<Result<PagedResult<ForecastEvaluationResponse>>> Handle(
        ListForecastEvaluationsQuery query, CancellationToken ct)
    {
        var page = await _evaluations.ListAsync(e =>
            query.ForecastId == null || e.ForecastId == query.ForecastId,
            query.Paging, ct);
        return Result<PagedResult<ForecastEvaluationResponse>>.Success(
            new PagedResult<ForecastEvaluationResponse>(
                page.Items.Select(ForecastEvaluationResponse.From).ToList(),
                page.Page, page.PageSize, page.Total));
    }
}
