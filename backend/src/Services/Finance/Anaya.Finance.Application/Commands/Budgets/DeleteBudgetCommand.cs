using Anaya.Finance.Application.Cqrs;
using Anaya.Finance.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Finance.Application.Commands.Budgets;

/// <summary>
/// Deletes a DRAFT budget. An APPROVED budget is a frozen plan and cannot
/// be deleted — it is superseded by a new budget row.
/// </summary>
public sealed record DeleteBudgetCommand(Guid BudgetId) : ICommand;

public sealed class DeleteBudgetCommandValidator : AbstractValidator<DeleteBudgetCommand>
{
    public DeleteBudgetCommandValidator()
    {
        RuleFor(x => x.BudgetId).NotEmpty();
    }
}

public sealed class DeleteBudgetCommandHandler
    : IRequestHandler<DeleteBudgetCommand, Result>
{
    private readonly IBudgetRepository _budgets;
    private readonly IUnitOfWork _uow;

    public DeleteBudgetCommandHandler(IBudgetRepository budgets, IUnitOfWork uow)
    {
        _budgets = budgets;
        _uow = uow;
    }

    public async Task<Result> Handle(DeleteBudgetCommand cmd, CancellationToken ct)
    {
        var budget = await _budgets.GetByIdAsync(cmd.BudgetId, ct);
        if (budget is null)
        {
            return Result.Failure(Errors.NotFound("Budget"));
        }

        if (budget.Status != Domain.Budget.Draft)
        {
            return Result.Failure(Errors.Validation(
                "Only a DRAFT budget can be deleted."));
        }

        _budgets.Remove(budget);
        await _uow.SaveChangesAsync(ct);
        return Result.Success();
    }
}
