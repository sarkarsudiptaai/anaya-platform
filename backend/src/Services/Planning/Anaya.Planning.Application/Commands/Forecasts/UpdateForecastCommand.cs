using Anaya.Planning.Application.Cqrs;
using Anaya.Planning.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Planning.Application.Commands.Forecasts;

/// <summary>
/// Changes the forecast quantity. A forecast that has been evaluated is
/// a measured record and is no longer edited — 400.
/// </summary>
public sealed record UpdateForecastCommand(Guid ForecastId, UpdateForecastRequest Request)
    : ICommand<ForecastResponse>;

public sealed class UpdateForecastCommandValidator : AbstractValidator<UpdateForecastCommand>
{
    public UpdateForecastCommandValidator()
    {
        RuleFor(x => x.ForecastId).NotEmpty();
        RuleFor(x => x.Request.ForecastQty).GreaterThanOrEqualTo(0);
    }
}

public sealed class UpdateForecastCommandHandler
    : IRequestHandler<UpdateForecastCommand, Result<ForecastResponse>>
{
    private readonly IForecastRepository _forecasts;
    private readonly IForecastEvaluationRepository _evaluations;
    private readonly IUnitOfWork _uow;

    public UpdateForecastCommandHandler(IForecastRepository forecasts,
        IForecastEvaluationRepository evaluations, IUnitOfWork uow)
    {
        _forecasts = forecasts;
        _evaluations = evaluations;
        _uow = uow;
    }

    public async Task<Result<ForecastResponse>> Handle(UpdateForecastCommand cmd,
        CancellationToken ct)
    {
        var forecast = await _forecasts.GetByIdAsync(cmd.ForecastId, ct);
        if (forecast is null)
        {
            return Result<ForecastResponse>.Failure(Errors.NotFound("Forecast"));
        }

        if (await _evaluations.ExistsAsync(e => e.ForecastId == cmd.ForecastId, ct))
        {
            return Result<ForecastResponse>.Failure(Errors.Validation(
                "A forecast that has been evaluated cannot be changed."));
        }

        var updated = forecast.UpdateForecastQty(cmd.Request.ForecastQty);
        if (updated.IsFailure)
        {
            return Result<ForecastResponse>.Failure(updated.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result<ForecastResponse>.Success(ForecastResponse.From(forecast));
    }
}
