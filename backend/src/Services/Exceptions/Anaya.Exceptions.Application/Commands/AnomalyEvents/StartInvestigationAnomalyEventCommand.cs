using Anaya.Exceptions.Application.Cqrs;
using Anaya.Exceptions.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Exceptions.Application.Commands.AnomalyEvents;

/// <summary>
/// Moves an OPEN anomaly to INVESTIGATING. No outbox event — starting an
/// investigation is a working state, not a business event for other services.
/// </summary>
public sealed record StartInvestigationAnomalyEventCommand(Guid AnomalyEventId)
    : ICommand<AnomalyEventResponse>;

public sealed class StartInvestigationAnomalyEventCommandValidator
    : AbstractValidator<StartInvestigationAnomalyEventCommand>
{
    public StartInvestigationAnomalyEventCommandValidator()
    {
        RuleFor(x => x.AnomalyEventId).NotEmpty();
    }
}

public sealed class StartInvestigationAnomalyEventCommandHandler
    : IRequestHandler<StartInvestigationAnomalyEventCommand,
        Result<AnomalyEventResponse>>
{
    private readonly IAnomalyEventRepository _anomalies;
    private readonly IUnitOfWork _uow;

    public StartInvestigationAnomalyEventCommandHandler(
        IAnomalyEventRepository anomalies, IUnitOfWork uow)
    {
        _anomalies = anomalies;
        _uow = uow;
    }

    public async Task<Result<AnomalyEventResponse>> Handle(
        StartInvestigationAnomalyEventCommand cmd, CancellationToken ct)
    {
        var anomaly = await _anomalies.GetByIdAsync(cmd.AnomalyEventId, ct);
        if (anomaly is null)
        {
            return Result<AnomalyEventResponse>.Failure(
                Errors.NotFound("AnomalyEvent"));
        }

        var started = anomaly.StartInvestigation();
        if (started.IsFailure)
        {
            return Result<AnomalyEventResponse>.Failure(started.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result<AnomalyEventResponse>.Success(AnomalyEventResponse.From(anomaly));
    }
}
