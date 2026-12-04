using Anaya.Exceptions.Application.Cqrs;
using Anaya.Exceptions.Application.Repositories;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Exceptions.Application.Commands.AnomalyEvents;

/// <summary>
/// Resolves an OPEN or INVESTIGATING anomaly. Emits <c>AnomalyResolved</c>.
/// </summary>
public sealed record ResolveAnomalyEventCommand(Guid AnomalyEventId)
    : ICommand<AnomalyEventResponse>;

public sealed class ResolveAnomalyEventCommandValidator
    : AbstractValidator<ResolveAnomalyEventCommand>
{
    public ResolveAnomalyEventCommandValidator()
    {
        RuleFor(x => x.AnomalyEventId).NotEmpty();
    }
}

public sealed class ResolveAnomalyEventCommandHandler
    : IRequestHandler<ResolveAnomalyEventCommand, Result<AnomalyEventResponse>>
{
    private readonly IAnomalyEventRepository _anomalies;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public ResolveAnomalyEventCommandHandler(IAnomalyEventRepository anomalies,
        IUnitOfWork uow, IOutboxWriter outbox, ITenantProvider tenant)
    {
        _anomalies = anomalies;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<AnomalyEventResponse>> Handle(
        ResolveAnomalyEventCommand cmd, CancellationToken ct)
    {
        var anomaly = await _anomalies.GetByIdAsync(cmd.AnomalyEventId, ct);
        if (anomaly is null)
        {
            return Result<AnomalyEventResponse>.Failure(
                Errors.NotFound("AnomalyEvent"));
        }

        var resolved = anomaly.Resolve();
        if (resolved.IsFailure)
        {
            return Result<AnomalyEventResponse>.Failure(resolved.Error!);
        }

        await _outbox.AddAsync("AnomalyEvent", anomaly.Id, nameof(AnomalyResolved),
            new AnomalyResolved(_tenant.TenantId, anomaly.Id, anomaly.RuleCode,
                anomaly.EntityType, anomaly.EntityId, anomaly.Severity,
                DateTimeOffset.UtcNow), ct);

        await _uow.SaveChangesAsync(ct);
        return Result<AnomalyEventResponse>.Success(AnomalyEventResponse.From(anomaly));
    }
}
