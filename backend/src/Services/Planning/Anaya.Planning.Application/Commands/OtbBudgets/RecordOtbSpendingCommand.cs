using Anaya.Planning.Application.Cqrs;
using Anaya.Planning.Application.Repositories;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Planning.Application.Commands.OtbBudgets;

/// <summary>
/// Adds spending against an OTB budget. No cap is enforced — the DDL
/// carries none, so spending past the budget is recorded, not refused.
/// Emits <c>OtbSpendingRecorded</c> with the new spent total.
/// </summary>
public sealed record RecordOtbSpendingCommand(Guid OtbBudgetId, RecordOtbSpendingRequest Request)
    : ICommand<OtbBudgetResponse>;

public sealed class RecordOtbSpendingCommandValidator : AbstractValidator<RecordOtbSpendingCommand>
{
    public RecordOtbSpendingCommandValidator()
    {
        RuleFor(x => x.OtbBudgetId).NotEmpty();
        RuleFor(x => x.Request.Amount).GreaterThanOrEqualTo(0);
    }
}

public sealed class RecordOtbSpendingCommandHandler
    : IRequestHandler<RecordOtbSpendingCommand, Result<OtbBudgetResponse>>
{
    private readonly IOtbBudgetRepository _budgets;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public RecordOtbSpendingCommandHandler(IOtbBudgetRepository budgets,
        IUnitOfWork uow, IOutboxWriter outbox, ITenantProvider tenant)
    {
        _budgets = budgets;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<OtbBudgetResponse>> Handle(RecordOtbSpendingCommand cmd,
        CancellationToken ct)
    {
        var budget = await _budgets.GetByIdAsync(cmd.OtbBudgetId, ct);
        if (budget is null)
        {
            return Result<OtbBudgetResponse>.Failure(Errors.NotFound("OtbBudget"));
        }

        var recorded = budget.RecordSpending(cmd.Request.Amount);
        if (recorded.IsFailure)
        {
            return Result<OtbBudgetResponse>.Failure(recorded.Error!);
        }

        await _outbox.AddAsync("OtbBudget", budget.Id, nameof(OtbSpendingRecorded),
            new OtbSpendingRecorded(_tenant.TenantId, budget.Id, budget.Period,
                cmd.Request.Amount, budget.SpentAmount, DateTimeOffset.UtcNow), ct);

        await _uow.SaveChangesAsync(ct);
        return Result<OtbBudgetResponse>.Success(OtbBudgetResponse.From(budget));
    }
}
