using Anaya.Exceptions.Application.Cqrs;
using Anaya.Exceptions.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Exceptions.Application.Queries.AiRecommendations;

public sealed record GetAiRecommendationByIdQuery(Guid AiRecommendationId)
    : IQuery<AiRecommendationResponse>;

public sealed class GetAiRecommendationByIdQueryValidator
    : AbstractValidator<GetAiRecommendationByIdQuery>
{
    public GetAiRecommendationByIdQueryValidator()
    {
        RuleFor(x => x.AiRecommendationId).NotEmpty();
    }
}

public sealed class GetAiRecommendationByIdQueryHandler
    : IRequestHandler<GetAiRecommendationByIdQuery,
        Result<AiRecommendationResponse>>
{
    private readonly IAiRecommendationRepository _recommendations;

    public GetAiRecommendationByIdQueryHandler(
        IAiRecommendationRepository recommendations)
    {
        _recommendations = recommendations;
    }

    public async Task<Result<AiRecommendationResponse>> Handle(
        GetAiRecommendationByIdQuery query, CancellationToken ct)
    {
        var recommendation = await _recommendations.GetByIdAsync(
            query.AiRecommendationId, ct);
        if (recommendation is null)
        {
            return Result<AiRecommendationResponse>.Failure(
                Errors.NotFound("AiRecommendation"));
        }

        return Result<AiRecommendationResponse>.Success(
            AiRecommendationResponse.From(recommendation));
    }
}
