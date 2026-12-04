using Anaya.Finance.Application.Cqrs;
using Anaya.Finance.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Finance.Application.Commands.Budgets;

/// <summary>
/// Creates a DRAFT budget. A budget is a planning figure only — nothing
/// in this service enforces spending against it, because the DDL states no
/// enforcement rule and none is invented here.
/// </summary>
public sealed record CreateBudgetCommand(CreateBudgetRequest Request)
    : ICommand<BudgetResponse>;

public sealed class CreateBudgetCommandValidator : AbstractValidator<CreateBudgetCommand>
{
    public CreateBudgetCommandValidator()
    {
        RuleFor(x => x.Request.FiscalYear).NotEmpty().MaximumLength(32);
        RuleFor(x => x.Request.Module).NotEmpty().MaximumLength(64);
        RuleFor(x => x.Request.Amount).GreaterThan(0);
    }
}

public sealed class CreateBudgetCommandHandler
    : IRequestHandler<CreateBudgetCommand, Result<BudgetResponse>>
{
    private readonly IBudgetRepository _budgets;
    private readonly IUnitOfWork _uow;

    public CreateBudgetCommandHandler(IBudgetRepository budgets, IUnitOfWork uow)
    {
        _budgets = budgets;
        _uow = uow;
    }

    public async Task<Result<BudgetResponse>> Handle(CreateBudgetCommand cmd,
        CancellationToken ct)
    {
        var request = cmd.Request;

        var created = Domain.Budget.Create(request.FiscalYear, request.Module,
            request.Amount);
        if (created.IsFailure)
        {
            return Result<BudgetResponse>.Failure(created.Error!);
        }

        var budget = created.Value!;
        _budgets.Add(budget);
        await _uow.SaveChangesAsync(ct);
        return Result<BudgetResponse>.Success(BudgetResponse.From(budget));
    }
}
