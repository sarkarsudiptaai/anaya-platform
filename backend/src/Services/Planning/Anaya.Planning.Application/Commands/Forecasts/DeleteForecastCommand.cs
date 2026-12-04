using Anaya.Planning.Application.Cqrs;
using Anaya.Planning.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Planning.Application.Commands.Forecasts;

/// <summary>
/// Deletes a forecast. A forecast that has been evaluated is a measured
/// record and is never deleted — 409.
/// </summary>
public sealed record DeleteForecastCommand(Guid ForecastId) : ICommand;

public sealed class DeleteForecastCommandValidator : AbstractValidator<DeleteForecastCommand>
{
    public DeleteForecastCommandValidator()
    {
        RuleFor(x => x.ForecastId).NotEmpty();
    }
}

public sealed class DeleteForecastCommandHandler
    : IRequestHandler<DeleteForecastCommand, Result>
{
    private readonly IForecastRepository _forecasts;
    private readonly IForecastEvaluationRepository _evaluations;
    private readonly IUnitOfWork _uow;

    public DeleteForecastCommandHandler(IForecastRepository forecasts,
        IForecastEvaluationRepository evaluations, IUnitOfWork uow)
    {
        _forecasts = forecasts;
        _evaluations = evaluations;
        _uow = uow;
    }

    public async Task<Result> Handle(DeleteForecastCommand cmd, CancellationToken ct)
    {
        var forecast = await _forecasts.GetByIdAsync(cmd.ForecastId, ct);
        if (forecast is null)
        {
            return Result.Failure(Errors.NotFound("Forecast"));
        }

        if (await _evaluations.ExistsAsync(e => e.ForecastId == cmd.ForecastId, ct))
        {
            return Result.Failure(Errors.Conflict(
                "A forecast that has been evaluated cannot be deleted."));
        }

        _forecasts.Remove(forecast);
        await _uow.SaveChangesAsync(ct);
        return Result.Success();
    }
}
