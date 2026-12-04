using Anaya.Planning.Application.Cqrs;
using Anaya.Planning.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Planning.Application.Commands.Plans;

/// <summary>
/// Deletes a DRAFT plan. An APPROVED plan is a decided record and is
/// never deleted — 409.
/// </summary>
public sealed record DeletePlanCommand(Guid PlanId) : ICommand;

public sealed class DeletePlanCommandValidator : AbstractValidator<DeletePlanCommand>
{
    public DeletePlanCommandValidator()
    {
        RuleFor(x => x.PlanId).NotEmpty();
    }
}

public sealed class DeletePlanCommandHandler
    : IRequestHandler<DeletePlanCommand, Result>
{
    private readonly IPlanRepository _plans;
    private readonly IUnitOfWork _uow;

    public DeletePlanCommandHandler(IPlanRepository plans, IUnitOfWork uow)
    {
        _plans = plans;
        _uow = uow;
    }

    public async Task<Result> Handle(DeletePlanCommand cmd, CancellationToken ct)
    {
        var plan = await _plans.GetByIdAsync(cmd.PlanId, ct);
        if (plan is null)
        {
            return Result.Failure(Errors.NotFound("Plan"));
        }

        if (plan.Status != Domain.Plan.Draft)
        {
            return Result.Failure(Errors.Conflict(
                "Only a DRAFT plan can be deleted."));
        }

        _plans.Remove(plan);
        await _uow.SaveChangesAsync(ct);
        return Result.Success();
    }
}
