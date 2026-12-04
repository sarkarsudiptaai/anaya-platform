using Anaya.Planning.Application.Cqrs;
using Anaya.Planning.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Planning.Application.Queries.Forecasts;

public sealed record GetForecastByIdQuery(Guid ForecastId)
    : IQuery<ForecastResponse>;

public sealed class GetForecastByIdQueryValidator
    : AbstractValidator<GetForecastByIdQuery>
{
    public GetForecastByIdQueryValidator()
    {
        RuleFor(x => x.ForecastId).NotEmpty();
    }
}

public sealed class GetForecastByIdQueryHandler
    : IRequestHandler<GetForecastByIdQuery, Result<ForecastResponse>>
{
    private readonly IForecastRepository _forecasts;

    public GetForecastByIdQueryHandler(IForecastRepository forecasts)
    {
        _forecasts = forecasts;
    }

    public async Task<Result<ForecastResponse>> Handle(GetForecastByIdQuery query,
        CancellationToken ct)
    {
        var forecast = await _forecasts.GetByIdAsync(query.ForecastId, ct);
        if (forecast is null)
        {
            return Result<ForecastResponse>.Failure(Errors.NotFound("Forecast"));
        }

        return Result<ForecastResponse>.Success(ForecastResponse.From(forecast));
    }
}
