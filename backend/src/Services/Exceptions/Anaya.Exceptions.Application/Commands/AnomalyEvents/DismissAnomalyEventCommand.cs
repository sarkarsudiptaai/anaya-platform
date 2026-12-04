using Anaya.Exceptions.Application.Cqrs;
using Anaya.Exceptions.Application.Repositories;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Exceptions.Application.Commands.AnomalyEvents;

/// <summary>
/// Dismisses an OPEN or INVESTIGATING anomaly (a false positive, seen by
/// a person). Emits <c>AnomalyDismissed</c>.
/// </summary>
public sealed record DismissAnomalyEventCommand(Guid AnomalyEventId)
    : ICommand<AnomalyEventResponse>;

public sealed class DismissAnomalyEventCommandValidator
    : AbstractValidator<DismissAnomalyEventCommand>
{
    public DismissAnomalyEventCommandValidator()
    {
        RuleFor(x => x.AnomalyEventId).NotEmpty();
    }
}

public sealed class DismissAnomalyEventCommandHandler
    : IRequestHandler<DismissAnomalyEventCommand, Result<AnomalyEventResponse>>
{
    private readonly IAnomalyEventRepository _anomalies;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public DismissAnomalyEventCommandHandler(IAnomalyEventRepository anomalies,
        IUnitOfWork uow, IOutboxWriter outbox, ITenantProvider tenant)
    {
        _anomalies = anomalies;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<AnomalyEventResponse>> Handle(
        DismissAnomalyEventCommand cmd, CancellationToken ct)
    {
        var anomaly = await _anomalies.GetByIdAsync(cmd.AnomalyEventId, ct);
        if (anomaly is null)
        {
            return Result<AnomalyEventResponse>.Failure(
                Errors.NotFound("AnomalyEvent"));
        }

        var dismissed = anomaly.Dismiss();
        if (dismissed.IsFailure)
        {
            return Result<AnomalyEventResponse>.Failure(dismissed.Error!);
        }

        await _outbox.AddAsync("AnomalyEvent", anomaly.Id, nameof(AnomalyDismissed),
            new AnomalyDismissed(_tenant.TenantId, anomaly.Id, anomaly.RuleCode,
                anomaly.EntityType, anomaly.EntityId, anomaly.Severity,
                DateTimeOffset.UtcNow), ct);

        await _uow.SaveChangesAsync(ct);
        return Result<AnomalyEventResponse>.Success(AnomalyEventResponse.From(anomaly));
    }
}
