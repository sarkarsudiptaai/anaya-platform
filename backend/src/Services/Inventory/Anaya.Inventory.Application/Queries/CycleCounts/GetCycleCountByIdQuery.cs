using Anaya.Inventory.Application.Cqrs;
using Anaya.Inventory.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Inventory.Application.Queries.CycleCounts;

public sealed record GetCycleCountByIdQuery(Guid CycleCountId) : IQuery<CycleCountResponse>;

public sealed class GetCycleCountByIdQueryValidator : AbstractValidator<GetCycleCountByIdQuery>
{
    public GetCycleCountByIdQueryValidator()
    {
        RuleFor(x => x.CycleCountId).NotEmpty();
    }
}

public sealed class GetCycleCountByIdQueryHandler : IRequestHandler<GetCycleCountByIdQuery, Result<CycleCountResponse>>
{
    private readonly ICycleCountRepository _counts;

    public GetCycleCountByIdQueryHandler(ICycleCountRepository counts)
    {
        _counts = counts;
    }

    public async Task<Result<CycleCountResponse>> Handle(GetCycleCountByIdQuery query, CancellationToken ct)
    {
        var count = await _counts.GetByIdAsync(query.CycleCountId, ct);
        if (count is null)
        {
            return Result<CycleCountResponse>.Failure(Errors.NotFound("CycleCount"));
        }

        return Result<CycleCountResponse>.Success(CycleCountResponse.From(count));
    }
}
