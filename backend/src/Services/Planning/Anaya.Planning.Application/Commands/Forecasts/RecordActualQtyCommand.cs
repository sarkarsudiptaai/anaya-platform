using Anaya.Planning.Application.Cqrs;
using Anaya.Planning.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Planning.Application.Commands.Forecasts;

/// <summary>
/// Records the actual quantity for the period, as the period's sales
/// become known. The caller states the actual — no actuals-aggregation
/// rule exists in the DDL, so none is invented here. A forecast that has
/// been evaluated is a measured record and its actual is no longer
/// re-recorded — 400.
/// </summary>
public sealed record RecordActualQtyCommand(Guid ForecastId, RecordActualQtyRequest Request)
    : ICommand<ForecastResponse>;

public sealed class RecordActualQtyCommandValidator : AbstractValidator<RecordActualQtyCommand>
{
    public RecordActualQtyCommandValidator()
    {
        RuleFor(x => x.ForecastId).NotEmpty();
        RuleFor(x => x.Request.ActualQty).GreaterThanOrEqualTo(0)
            .When(x => x.Request.ActualQty.HasValue);
    }
}

public sealed class RecordActualQtyCommandHandler
    : IRequestHandler<RecordActualQtyCommand, Result<ForecastResponse>>
{
    private readonly IForecastRepository _forecasts;
    private readonly IForecastEvaluationRepository _evaluations;
    private readonly IUnitOfWork _uow;

    public RecordActualQtyCommandHandler(IForecastRepository forecasts,
        IForecastEvaluationRepository evaluations, IUnitOfWork uow)
    {
        _forecasts = forecasts;
        _evaluations = evaluations;
        _uow = uow;
    }

    public async Task<Result<ForecastResponse>> Handle(RecordActualQtyCommand cmd,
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

        var recorded = forecast.RecordActualQty(cmd.Request.ActualQty);
        if (recorded.IsFailure)
        {
            return Result<ForecastResponse>.Failure(recorded.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result<ForecastResponse>.Success(ForecastResponse.From(forecast));
    }
}
