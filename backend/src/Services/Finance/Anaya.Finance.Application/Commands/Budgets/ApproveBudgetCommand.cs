using Anaya.Finance.Application.Cqrs;
using Anaya.Finance.Application.Repositories;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Finance.Application.Commands.Budgets;

/// <summary>
/// Approves a DRAFT budget, freezing it as the plan for its fiscal year
/// and module. Emits <c>BudgetApproved</c>.
/// </summary>
public sealed record ApproveBudgetCommand(Guid BudgetId) : ICommand<BudgetResponse>;

public sealed class ApproveBudgetCommandValidator : AbstractValidator<ApproveBudgetCommand>
{
    public ApproveBudgetCommandValidator()
    {
        RuleFor(x => x.BudgetId).NotEmpty();
    }
}

public sealed class ApproveBudgetCommandHandler
    : IRequestHandler<ApproveBudgetCommand, Result<BudgetResponse>>
{
    private readonly IBudgetRepository _budgets;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public ApproveBudgetCommandHandler(IBudgetRepository budgets, IUnitOfWork uow,
        IOutboxWriter outbox, ITenantProvider tenant)
    {
        _budgets = budgets;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<BudgetResponse>> Handle(ApproveBudgetCommand cmd,
        CancellationToken ct)
    {
        var budget = await _budgets.GetByIdAsync(cmd.BudgetId, ct);
        if (budget is null)
        {
            return Result<BudgetResponse>.Failure(Errors.NotFound("Budget"));
        }

        var approved = budget.Approve();
        if (approved.IsFailure)
        {
            return Result<BudgetResponse>.Failure(approved.Error!);
        }

        await _outbox.AddAsync("Budget", budget.Id, nameof(BudgetApproved),
            new BudgetApproved(_tenant.TenantId, budget.Id, budget.FiscalYear,
                budget.Module, budget.Amount, DateTimeOffset.UtcNow), ct);

        await _uow.SaveChangesAsync(ct);
        return Result<BudgetResponse>.Success(BudgetResponse.From(budget));
    }
}
