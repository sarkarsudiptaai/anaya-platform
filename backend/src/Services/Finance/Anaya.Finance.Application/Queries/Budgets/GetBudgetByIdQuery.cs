using Anaya.Finance.Application.Cqrs;
using Anaya.Finance.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Finance.Application.Queries.Budgets;

public sealed record GetBudgetByIdQuery(Guid BudgetId) : IQuery<BudgetResponse>;

public sealed class GetBudgetByIdQueryValidator : AbstractValidator<GetBudgetByIdQuery>
{
    public GetBudgetByIdQueryValidator()
    {
        RuleFor(x => x.BudgetId).NotEmpty();
    }
}

public sealed class GetBudgetByIdQueryHandler
    : IRequestHandler<GetBudgetByIdQuery, Result<BudgetResponse>>
{
    private readonly IBudgetRepository _budgets;

    public GetBudgetByIdQueryHandler(IBudgetRepository budgets)
    {
        _budgets = budgets;
    }

    public async Task<Result<BudgetResponse>> Handle(GetBudgetByIdQuery query,
        CancellationToken ct)
    {
        var budget = await _budgets.GetByIdAsync(query.BudgetId, ct);
        if (budget is null)
        {
            return Result<BudgetResponse>.Failure(Errors.NotFound("Budget"));
        }

        return Result<BudgetResponse>.Success(BudgetResponse.From(budget));
    }
}
