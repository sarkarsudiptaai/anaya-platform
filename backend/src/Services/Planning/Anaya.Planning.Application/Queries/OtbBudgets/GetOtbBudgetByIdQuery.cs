using Anaya.Planning.Application.Cqrs;
using Anaya.Planning.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Planning.Application.Queries.OtbBudgets;

public sealed record GetOtbBudgetByIdQuery(Guid OtbBudgetId)
    : IQuery<OtbBudgetResponse>;

public sealed class GetOtbBudgetByIdQueryValidator
    : AbstractValidator<GetOtbBudgetByIdQuery>
{
    public GetOtbBudgetByIdQueryValidator()
    {
        RuleFor(x => x.OtbBudgetId).NotEmpty();
    }
}

public sealed class GetOtbBudgetByIdQueryHandler
    : IRequestHandler<GetOtbBudgetByIdQuery, Result<OtbBudgetResponse>>
{
    private readonly IOtbBudgetRepository _budgets;

    public GetOtbBudgetByIdQueryHandler(IOtbBudgetRepository budgets)
    {
        _budgets = budgets;
    }

    public async Task<Result<OtbBudgetResponse>> Handle(GetOtbBudgetByIdQuery query,
        CancellationToken ct)
    {
        var budget = await _budgets.GetByIdAsync(query.OtbBudgetId, ct);
        if (budget is null)
        {
            return Result<OtbBudgetResponse>.Failure(Errors.NotFound("OtbBudget"));
        }

        return Result<OtbBudgetResponse>.Success(OtbBudgetResponse.From(budget));
    }
}
