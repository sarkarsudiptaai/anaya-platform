using Anaya.Exceptions.Domain;

namespace Anaya.Exceptions.Application;

public sealed record CreateAiRecommendationRequest(string RecommendationType,
    Guid EntityId, string Payload, decimal? Confidence);

public sealed record AiRecommendationResponse(Guid Id, string RecommendationType,
    Guid EntityId, string Payload, decimal? Confidence, string Status,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, int Version)
{
    public static AiRecommendationResponse From(AiRecommendation e) => new(e.Id,
        e.RecommendationType, e.EntityId, e.Payload, e.Confidence, e.Status,
        e.CreatedAt, e.UpdatedAt, e.Version);
}
