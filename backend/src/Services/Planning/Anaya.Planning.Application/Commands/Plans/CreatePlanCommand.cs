using Anaya.Planning.Application.Cqrs;
using Anaya.Planning.Application.Repositories;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Planning.Application.Commands.Plans;

/// <summary>
/// Creates a DRAFT plan. The DDL carries no unique constraint on plans,
/// so no duplicate check is made. Emits <c>PlanCreated</c>.
/// </summary>
public sealed record CreatePlanCommand(CreatePlanRequest Request)
    : ICommand<PlanResponse>;

public sealed class CreatePlanCommandValidator : AbstractValidator<CreatePlanCommand>
{
    public CreatePlanCommandValidator()
    {
        RuleFor(x => x.Request.PlanType).NotEmpty().MaximumLength(32);
        RuleFor(x => x.Request.Period).NotEmpty().MaximumLength(32);
        RuleFor(x => x.Request.StoreId).Must(id => id is null || id != Guid.Empty)
            .WithMessage("StoreId must be empty or a valid id.");
    }
}

public sealed class CreatePlanCommandHandler
    : IRequestHandler<CreatePlanCommand, Result<PlanResponse>>
{
    private readonly IPlanRepository _plans;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public CreatePlanCommandHandler(IPlanRepository plans, IUnitOfWork uow,
        IOutboxWriter outbox, ITenantProvider tenant)
    {
        _plans = plans;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<PlanResponse>> Handle(CreatePlanCommand cmd,
        CancellationToken ct)
    {
        var request = cmd.Request;

        var created = Domain.Plan.Create(request.PlanType, request.Period,
            request.StoreId);
        if (created.IsFailure)
        {
            return Result<PlanResponse>.Failure(created.Error!);
        }

        var plan = created.Value!;
        _plans.Add(plan);

        await _outbox.AddAsync("Plan", plan.Id, nameof(PlanCreated),
            new PlanCreated(_tenant.TenantId, plan.Id, plan.PlanType, plan.Period,
                plan.StoreId, DateTimeOffset.UtcNow), ct);

        await _uow.SaveChangesAsync(ct);
        return Result<PlanResponse>.Success(PlanResponse.From(plan));
    }
}
