using Anaya.Planning.Application.Cqrs;
using Anaya.Planning.Application.Repositories;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Planning.Application.Commands.Plans;

/// <summary>
/// Approves a DRAFT plan (DRAFT → APPROVED). Approval is a recorded
/// decision; an approved plan is never edited or deleted. Emits
/// <c>PlanApproved</c>.
/// </summary>
public sealed record ApprovePlanCommand(Guid PlanId)
    : ICommand<PlanResponse>;

public sealed class ApprovePlanCommandValidator : AbstractValidator<ApprovePlanCommand>
{
    public ApprovePlanCommandValidator()
    {
        RuleFor(x => x.PlanId).NotEmpty();
    }
}

public sealed class ApprovePlanCommandHandler
    : IRequestHandler<ApprovePlanCommand, Result<PlanResponse>>
{
    private readonly IPlanRepository _plans;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public ApprovePlanCommandHandler(IPlanRepository plans, IUnitOfWork uow,
        IOutboxWriter outbox, ITenantProvider tenant)
    {
        _plans = plans;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<PlanResponse>> Handle(ApprovePlanCommand cmd,
        CancellationToken ct)
    {
        var plan = await _plans.GetByIdAsync(cmd.PlanId, ct);
        if (plan is null)
        {
            return Result<PlanResponse>.Failure(Errors.NotFound("Plan"));
        }

        var approved = plan.Approve();
        if (approved.IsFailure)
        {
            return Result<PlanResponse>.Failure(approved.Error!);
        }

        await _outbox.AddAsync("Plan", plan.Id, nameof(PlanApproved),
            new PlanApproved(_tenant.TenantId, plan.Id, plan.PlanType, plan.Period,
                DateTimeOffset.UtcNow), ct);

        await _uow.SaveChangesAsync(ct);
        return Result<PlanResponse>.Success(PlanResponse.From(plan));
    }
}
