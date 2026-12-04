using Anaya.Exceptions.Application.Cqrs;
using Anaya.Exceptions.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Exceptions.Application.Queries.AnomalyEvents;

public sealed record GetAnomalyEventByIdQuery(Guid AnomalyEventId)
    : IQuery<AnomalyEventResponse>;

public sealed class GetAnomalyEventByIdQueryValidator
    : AbstractValidator<GetAnomalyEventByIdQuery>
{
    public GetAnomalyEventByIdQueryValidator()
    {
        RuleFor(x => x.AnomalyEventId).NotEmpty();
    }
}

public sealed class GetAnomalyEventByIdQueryHandler
    : IRequestHandler<GetAnomalyEventByIdQuery, Result<AnomalyEventResponse>>
{
    private readonly IAnomalyEventRepository _anomalies;

    public GetAnomalyEventByIdQueryHandler(IAnomalyEventRepository anomalies)
    {
        _anomalies = anomalies;
    }

    public async Task<Result<AnomalyEventResponse>> Handle(
        GetAnomalyEventByIdQuery query, CancellationToken ct)
    {
        var anomaly = await _anomalies.GetByIdAsync(query.AnomalyEventId, ct);
        if (anomaly is null)
        {
            return Result<AnomalyEventResponse>.Failure(
                Errors.NotFound("AnomalyEvent"));
        }

        return Result<AnomalyEventResponse>.Success(AnomalyEventResponse.From(anomaly));
    }
}
