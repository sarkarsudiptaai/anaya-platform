using Anaya.Finance.Application.Cqrs;
using Anaya.Finance.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Finance.Application.Commands.Budgets;

/// <summary>
/// Updates a DRAFT budget. An APPROVED budget is a frozen plan and can no
/// longer be updated — it is superseded by a new budget row.
/// </summary>
public sealed record UpdateBudgetCommand(Guid BudgetId, UpdateBudgetRequest Request)
    : ICommand<BudgetResponse>;

public sealed class UpdateBudgetCommandValidator : AbstractValidator<UpdateBudgetCommand>
{
    public UpdateBudgetCommandValidator()
    {
        RuleFor(x => x.BudgetId).NotEmpty();
        RuleFor(x => x.Request.FiscalYear).NotEmpty().MaximumLength(32);
        RuleFor(x => x.Request.Module).NotEmpty().MaximumLength(64);
        RuleFor(x => x.Request.Amount).GreaterThan(0);
    }
}

public sealed class UpdateBudgetCommandHandler
    : IRequestHandler<UpdateBudgetCommand, Result<BudgetResponse>>
{
    private readonly IBudgetRepository _budgets;
    private readonly IUnitOfWork _uow;

    public UpdateBudgetCommandHandler(IBudgetRepository budgets, IUnitOfWork uow)
    {
        _budgets = budgets;
        _uow = uow;
    }

    public async Task<Result<BudgetResponse>> Handle(UpdateBudgetCommand cmd,
        CancellationToken ct)
    {
        var budget = await _budgets.GetByIdAsync(cmd.BudgetId, ct);
        if (budget is null)
        {
            return Result<BudgetResponse>.Failure(Errors.NotFound("Budget"));
        }

        var updated = budget.Update(cmd.Request.FiscalYear, cmd.Request.Module,
            cmd.Request.Amount);
        if (updated.IsFailure)
        {
            return Result<BudgetResponse>.Failure(updated.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result<BudgetResponse>.Success(BudgetResponse.From(budget));
    }
}
