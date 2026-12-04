using Anaya.Planning.Application.Cqrs;
using Anaya.Planning.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Planning.Application.Queries.Plans;

public sealed record GetPlanByIdQuery(Guid PlanId)
    : IQuery<PlanResponse>;

public sealed class GetPlanByIdQueryValidator
    : AbstractValidator<GetPlanByIdQuery>
{
    public GetPlanByIdQueryValidator()
    {
        RuleFor(x => x.PlanId).NotEmpty();
    }
}

public sealed class GetPlanByIdQueryHandler
    : IRequestHandler<GetPlanByIdQuery, Result<PlanResponse>>
{
    private readonly IPlanRepository _plans;

    public GetPlanByIdQueryHandler(IPlanRepository plans)
    {
        _plans = plans;
    }

    public async Task<Result<PlanResponse>> Handle(GetPlanByIdQuery query,
        CancellationToken ct)
    {
        var plan = await _plans.GetByIdAsync(query.PlanId, ct);
        if (plan is null)
        {
            return Result<PlanResponse>.Failure(Errors.NotFound("Plan"));
        }

        return Result<PlanResponse>.Success(PlanResponse.From(plan));
    }
}
