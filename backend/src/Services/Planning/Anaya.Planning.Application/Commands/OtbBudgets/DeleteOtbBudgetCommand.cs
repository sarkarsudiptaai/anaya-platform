using Anaya.Planning.Application.Cqrs;
using Anaya.Planning.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Planning.Application.Commands.OtbBudgets;

/// <summary>
/// Deletes an OTB budget. A budget with recorded spending is a spent
/// record and is never deleted — 409.
/// </summary>
public sealed record DeleteOtbBudgetCommand(Guid OtbBudgetId) : ICommand;

public sealed class DeleteOtbBudgetCommandValidator : AbstractValidator<DeleteOtbBudgetCommand>
{
    public DeleteOtbBudgetCommandValidator()
    {
        RuleFor(x => x.OtbBudgetId).NotEmpty();
    }
}

public sealed class DeleteOtbBudgetCommandHandler
    : IRequestHandler<DeleteOtbBudgetCommand, Result>
{
    private readonly IOtbBudgetRepository _budgets;
    private readonly IUnitOfWork _uow;

    public DeleteOtbBudgetCommandHandler(IOtbBudgetRepository budgets, IUnitOfWork uow)
    {
        _budgets = budgets;
        _uow = uow;
    }

    public async Task<Result> Handle(DeleteOtbBudgetCommand cmd, CancellationToken ct)
    {
        var budget = await _budgets.GetByIdAsync(cmd.OtbBudgetId, ct);
        if (budget is null)
        {
            return Result.Failure(Errors.NotFound("OtbBudget"));
        }

        if (budget.SpentAmount > 0)
        {
            return Result.Failure(Errors.Conflict(
                "Only a budget with no recorded spending can be deleted."));
        }

        _budgets.Remove(budget);
        await _uow.SaveChangesAsync(ct);
        return Result.Success();
    }
}
