using Anaya.Planning.Application.Cqrs;
using Anaya.Planning.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Planning.Application.Queries.ForecastEvaluations;

public sealed record GetForecastEvaluationByIdQuery(Guid ForecastEvaluationId)
    : IQuery<ForecastEvaluationResponse>;

public sealed class GetForecastEvaluationByIdQueryValidator
    : AbstractValidator<GetForecastEvaluationByIdQuery>
{
    public GetForecastEvaluationByIdQueryValidator()
    {
        RuleFor(x => x.ForecastEvaluationId).NotEmpty();
    }
}

public sealed class GetForecastEvaluationByIdQueryHandler
    : IRequestHandler<GetForecastEvaluationByIdQuery,
        Result<ForecastEvaluationResponse>>
{
    private readonly IForecastEvaluationRepository _evaluations;

    public GetForecastEvaluationByIdQueryHandler(
        IForecastEvaluationRepository evaluations)
    {
        _evaluations = evaluations;
    }

    public async Task<Result<ForecastEvaluationResponse>> Handle(
        GetForecastEvaluationByIdQuery query, CancellationToken ct)
    {
        var evaluation = await _evaluations.GetByIdAsync(
            query.ForecastEvaluationId, ct);
        if (evaluation is null)
        {
            return Result<ForecastEvaluationResponse>.Failure(
                Errors.NotFound("ForecastEvaluation"));
        }

        return Result<ForecastEvaluationResponse>.Success(
            ForecastEvaluationResponse.From(evaluation));
    }
}
