using Anaya.Planning.Application.Cqrs;
using Anaya.Planning.Application.Repositories;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Planning.Application.Commands.OtbBudgets;

/// <summary>
/// Sets an open-to-buy budget for one period and (optionally) one
/// category. A budget is a planning figure only. Emits
/// <c>OtbBudgetSet</c>.
/// </summary>
public sealed record CreateOtbBudgetCommand(CreateOtbBudgetRequest Request)
    : ICommand<OtbBudgetResponse>;

public sealed class CreateOtbBudgetCommandValidator : AbstractValidator<CreateOtbBudgetCommand>
{
    public CreateOtbBudgetCommandValidator()
    {
        RuleFor(x => x.Request.Period).NotEmpty().MaximumLength(32);
        RuleFor(x => x.Request.CategoryId).Must(id => id is null || id != Guid.Empty)
            .WithMessage("CategoryId must be empty or a valid id.");
        RuleFor(x => x.Request.BudgetAmount).GreaterThanOrEqualTo(0);
    }
}

public sealed class CreateOtbBudgetCommandHandler
    : IRequestHandler<CreateOtbBudgetCommand, Result<OtbBudgetResponse>>
{
    private readonly IOtbBudgetRepository _budgets;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public CreateOtbBudgetCommandHandler(IOtbBudgetRepository budgets, IUnitOfWork uow,
        IOutboxWriter outbox, ITenantProvider tenant)
    {
        _budgets = budgets;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<OtbBudgetResponse>> Handle(CreateOtbBudgetCommand cmd,
        CancellationToken ct)
    {
        var request = cmd.Request;

        var created = Domain.OtbBudget.Create(request.Period, request.CategoryId,
            request.BudgetAmount);
        if (created.IsFailure)
        {
            return Result<OtbBudgetResponse>.Failure(created.Error!);
        }

        var budget = created.Value!;
        _budgets.Add(budget);

        await _outbox.AddAsync("OtbBudget", budget.Id, nameof(OtbBudgetSet),
            new OtbBudgetSet(_tenant.TenantId, budget.Id, budget.Period,
                budget.CategoryId, budget.BudgetAmount, DateTimeOffset.UtcNow), ct);

        await _uow.SaveChangesAsync(ct);
        return Result<OtbBudgetResponse>.Success(OtbBudgetResponse.From(budget));
    }
}
