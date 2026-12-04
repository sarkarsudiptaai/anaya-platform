using Anaya.Planning.Domain;

namespace Anaya.Planning.Application;

public sealed record CreateForecastEvaluationRequest(Guid ForecastId, decimal Wape,
    decimal Bias);

public sealed record ForecastEvaluationResponse(Guid Id, Guid ForecastId, decimal Wape,
    decimal Bias, DateTimeOffset EvaluatedAt,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, int Version)
{
    public static ForecastEvaluationResponse From(ForecastEvaluation e) => new(
        e.Id, e.ForecastId, e.Wape, e.Bias, e.EvaluatedAt, e.CreatedAt, e.UpdatedAt,
        e.Version);
}
