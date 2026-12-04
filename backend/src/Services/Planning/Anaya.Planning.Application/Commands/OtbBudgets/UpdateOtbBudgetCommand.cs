using Anaya.Planning.Application.Cqrs;
using Anaya.Planning.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Planning.Application.Commands.OtbBudgets;

/// <summary>
/// Changes the budget amount and/or category of an OTB budget. Spending
/// recorded so far is untouched.
/// </summary>
public sealed record UpdateOtbBudgetCommand(Guid OtbBudgetId, UpdateOtbBudgetRequest Request)
    : ICommand<OtbBudgetResponse>;

public sealed class UpdateOtbBudgetCommandValidator : AbstractValidator<UpdateOtbBudgetCommand>
{
    public UpdateOtbBudgetCommandValidator()
    {
        RuleFor(x => x.OtbBudgetId).NotEmpty();
        RuleFor(x => x.Request.BudgetAmount).GreaterThanOrEqualTo(0);
        RuleFor(x => x.Request.CategoryId).Must(id => id is null || id != Guid.Empty)
            .WithMessage("CategoryId must be empty or a valid id.");
    }
}

public sealed class UpdateOtbBudgetCommandHandler
    : IRequestHandler<UpdateOtbBudgetCommand, Result<OtbBudgetResponse>>
{
    private readonly IOtbBudgetRepository _budgets;
    private readonly IUnitOfWork _uow;

    public UpdateOtbBudgetCommandHandler(IOtbBudgetRepository budgets, IUnitOfWork uow)
    {
        _budgets = budgets;
        _uow = uow;
    }

    public async Task<Result<OtbBudgetResponse>> Handle(UpdateOtbBudgetCommand cmd,
        CancellationToken ct)
    {
        var budget = await _budgets.GetByIdAsync(cmd.OtbBudgetId, ct);
        if (budget is null)
        {
            return Result<OtbBudgetResponse>.Failure(Errors.NotFound("OtbBudget"));
        }

        var updated = budget.Update(cmd.Request.BudgetAmount, cmd.Request.CategoryId);
        if (updated.IsFailure)
        {
            return Result<OtbBudgetResponse>.Failure(updated.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result<OtbBudgetResponse>.Success(OtbBudgetResponse.From(budget));
    }
}
