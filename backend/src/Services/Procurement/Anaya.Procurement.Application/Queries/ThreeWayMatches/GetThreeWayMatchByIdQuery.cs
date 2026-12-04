using Anaya.Procurement.Application.Cqrs;
using Anaya.Procurement.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Procurement.Application.Queries.ThreeWayMatches;

public sealed record GetThreeWayMatchByIdQuery(Guid ThreeWayMatchId) : IQuery<ThreeWayMatchResponse>;

public sealed class GetThreeWayMatchByIdQueryValidator : AbstractValidator<GetThreeWayMatchByIdQuery>
{
    public GetThreeWayMatchByIdQueryValidator()
    {
        RuleFor(x => x.ThreeWayMatchId).NotEmpty();
    }
}

public sealed class GetThreeWayMatchByIdQueryHandler : IRequestHandler<GetThreeWayMatchByIdQuery, Result<ThreeWayMatchResponse>>
{
    private readonly IThreeWayMatchRepository _matches;

    public GetThreeWayMatchByIdQueryHandler(IThreeWayMatchRepository matches)
    {
        _matches = matches;
    }

    public async Task<Result<ThreeWayMatchResponse>> Handle(GetThreeWayMatchByIdQuery query, CancellationToken ct)
    {
        var match = await _matches.GetByIdAsync(query.ThreeWayMatchId, ct);
        if (match is null)
        {
            return Result<ThreeWayMatchResponse>.Failure(Errors.NotFound($"Three-way match {query.ThreeWayMatchId} was not found."));
        }

        return Result<ThreeWayMatchResponse>.Success(ThreeWayMatchResponse.From(match));
    }
}
