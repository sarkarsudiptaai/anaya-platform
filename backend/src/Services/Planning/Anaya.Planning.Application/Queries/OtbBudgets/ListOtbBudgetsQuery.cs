using Anaya.Planning.Application.Cqrs;
using Anaya.Planning.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Planning.Application.Queries.OtbBudgets;

/// <summary>
/// Paged OTB-budget list, filterable by period and category.
/// </summary>
public sealed record ListOtbBudgetsQuery(PaginationParams Paging, string? Period,
    Guid? CategoryId)
    : IQuery<PagedResult<OtbBudgetResponse>>;

public sealed class ListOtbBudgetsQueryValidator : AbstractValidator<ListOtbBudgetsQuery>
{
    public ListOtbBudgetsQueryValidator()
    {
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
    }
}

public sealed class ListOtbBudgetsQueryHandler
    : IRequestHandler<ListOtbBudgetsQuery, Result<PagedResult<OtbBudgetResponse>>>
{
    private readonly IOtbBudgetRepository _budgets;

    public ListOtbBudgetsQueryHandler(IOtbBudgetRepository budgets)
    {
        _budgets = budgets;
    }

    public async Task<Result<PagedResult<OtbBudgetResponse>>> Handle(
        ListOtbBudgetsQuery query, CancellationToken ct)
    {
        var page = await _budgets.ListAsync(b =>
            (query.Period == null || b.Period == query.Period)
            && (query.CategoryId == null || b.CategoryId == query.CategoryId),
            query.Paging, ct);
        return Result<PagedResult<OtbBudgetResponse>>.Success(
            new PagedResult<OtbBudgetResponse>(
                page.Items.Select(OtbBudgetResponse.From).ToList(),
                page.Page, page.PageSize, page.Total));
    }
}
