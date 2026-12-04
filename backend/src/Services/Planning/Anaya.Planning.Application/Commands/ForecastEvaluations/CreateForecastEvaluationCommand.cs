using Anaya.Planning.Application.Cqrs;
using Anaya.Planning.Application.Repositories;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Planning.Application.Commands.ForecastEvaluations;

/// <summary>
/// Records the accuracy of one forecast, per D8 K47 (WAPE and Bias).
/// The caller computes the two measures — the aggregate sums live outside
/// this row, so no computation is invented here. The forecast must exist
/// (404). An evaluation is a measured fact: it is never edited or deleted,
/// so there is no update or delete command for it. Emits
/// <c>ForecastEvaluated</c>, carrying the SKU, store and period so a
/// downstream consumer (Reporting) can read the accuracy without a
/// follow-up read.
/// </summary>
public sealed record CreateForecastEvaluationCommand(CreateForecastEvaluationRequest Request)
    : ICommand<ForecastEvaluationResponse>;

public sealed class CreateForecastEvaluationCommandValidator
    : AbstractValidator<CreateForecastEvaluationCommand>
{
    public CreateForecastEvaluationCommandValidator()
    {
        RuleFor(x => x.Request.ForecastId).NotEmpty();
        RuleFor(x => x.Request.Wape).GreaterThanOrEqualTo(0);
    }
}

public sealed class CreateForecastEvaluationCommandHandler
    : IRequestHandler<CreateForecastEvaluationCommand, Result<ForecastEvaluationResponse>>
{
    private readonly IForecastRepository _forecasts;
    private readonly IForecastEvaluationRepository _evaluations;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public CreateForecastEvaluationCommandHandler(IForecastRepository forecasts,
        IForecastEvaluationRepository evaluations, IUnitOfWork uow,
        IOutboxWriter outbox, ITenantProvider tenant)
    {
        _forecasts = forecasts;
        _evaluations = evaluations;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<ForecastEvaluationResponse>> Handle(
        CreateForecastEvaluationCommand cmd, CancellationToken ct)
    {
        var request = cmd.Request;

        var forecast = await _forecasts.GetByIdAsync(request.ForecastId, ct);
        if (forecast is null)
        {
            return Result<ForecastEvaluationResponse>.Failure(Errors.NotFound("Forecast"));
        }

        var created = Domain.ForecastEvaluation.Create(request.ForecastId,
            request.Wape, request.Bias);
        if (created.IsFailure)
        {
            return Result<ForecastEvaluationResponse>.Failure(created.Error!);
        }

        var evaluation = created.Value!;
        _evaluations.Add(evaluation);

        await _outbox.AddAsync("ForecastEvaluation", evaluation.Id,
            nameof(ForecastEvaluated),
            new ForecastEvaluated(_tenant.TenantId, evaluation.Id, forecast.Id,
                forecast.SkuId, forecast.StoreId, forecast.Period, evaluation.Wape,
                evaluation.Bias, DateTimeOffset.UtcNow), ct);

        await _uow.SaveChangesAsync(ct);
        return Result<ForecastEvaluationResponse>.Success(
            ForecastEvaluationResponse.From(evaluation));
    }
}
