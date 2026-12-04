using Anaya.Finance.Application.Cqrs;
using Anaya.Finance.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Finance.Application.Queries.Budgets;

/// <summary>
/// Paged budget list, filterable by fiscal year, module and status.
/// </summary>
public sealed record ListBudgetsQuery(PaginationParams Paging, string? FiscalYear,
    string? Module, string? Status) : IQuery<PagedResult<BudgetResponse>>;

public sealed class ListBudgetsQueryValidator : AbstractValidator<ListBudgetsQuery>
{
    public ListBudgetsQueryValidator()
    {
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
        RuleFor(x => x.FiscalYear).MaximumLength(32)
            .When(x => x.FiscalYear is not null);
        RuleFor(x => x.Module).MaximumLength(64).When(x => x.Module is not null);
        RuleFor(x => x.Status).Must(s => s is null
                or Domain.Budget.Draft or Domain.Budget.Approved)
            .WithMessage("Status must be DRAFT or APPROVED.");
    }
}

public sealed class ListBudgetsQueryHandler
    : IRequestHandler<ListBudgetsQuery, Result<PagedResult<BudgetResponse>>>
{
    private readonly IBudgetRepository _budgets;

    public ListBudgetsQueryHandler(IBudgetRepository budgets)
    {
        _budgets = budgets;
    }

    public async Task<Result<PagedResult<BudgetResponse>>> Handle(ListBudgetsQuery query,
        CancellationToken ct)
    {
        var page = await _budgets.ListAsync(b =>
            (query.FiscalYear == null || b.FiscalYear == query.FiscalYear)
            && (query.Module == null || b.Module == query.Module)
            && (query.Status == null || b.Status == query.Status),
            query.Paging, ct);
        return Result<PagedResult<BudgetResponse>>.Success(
            new PagedResult<BudgetResponse>(
                page.Items.Select(BudgetResponse.From).ToList(),
                page.Page, page.PageSize, page.Total));
    }
}
