using Anaya.Planning.Application.Cqrs;
using Anaya.Planning.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Planning.Application.Commands.Plans;

/// <summary>
/// Changes the period and store of a DRAFT plan. An APPROVED plan is
/// never edited.
/// </summary>
public sealed record UpdatePlanCommand(Guid PlanId, UpdatePlanRequest Request)
    : ICommand<PlanResponse>;

public sealed class UpdatePlanCommandValidator : AbstractValidator<UpdatePlanCommand>
{
    public UpdatePlanCommandValidator()
    {
        RuleFor(x => x.PlanId).NotEmpty();
        RuleFor(x => x.Request.Period).NotEmpty().MaximumLength(32);
        RuleFor(x => x.Request.StoreId).Must(id => id is null || id != Guid.Empty)
            .WithMessage("StoreId must be empty or a valid id.");
    }
}

public sealed class UpdatePlanCommandHandler
    : IRequestHandler<UpdatePlanCommand, Result<PlanResponse>>
{
    private readonly IPlanRepository _plans;
    private readonly IUnitOfWork _uow;

    public UpdatePlanCommandHandler(IPlanRepository plans, IUnitOfWork uow)
    {
        _plans = plans;
        _uow = uow;
    }

    public async Task<Result<PlanResponse>> Handle(UpdatePlanCommand cmd,
        CancellationToken ct)
    {
        var plan = await _plans.GetByIdAsync(cmd.PlanId, ct);
        if (plan is null)
        {
            return Result<PlanResponse>.Failure(Errors.NotFound("Plan"));
        }

        var updated = plan.Update(cmd.Request.Period, cmd.Request.StoreId);
        if (updated.IsFailure)
        {
            return Result<PlanResponse>.Failure(updated.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result<PlanResponse>.Success(PlanResponse.From(plan));
    }
}
