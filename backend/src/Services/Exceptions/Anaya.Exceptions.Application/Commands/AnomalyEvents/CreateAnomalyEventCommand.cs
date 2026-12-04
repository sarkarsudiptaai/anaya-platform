using Anaya.Exceptions.Application.Cqrs;
using Anaya.Exceptions.Application.Repositories;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Exceptions.Application.Commands.AnomalyEvents;

/// <summary>
/// Records a detected anomaly (one per rule hit). The rule code and
/// payload come from the detector — this service does not invent how
/// detection works. Emits <c>AnomalyDetected</c>.
/// </summary>
public sealed record CreateAnomalyEventCommand(CreateAnomalyEventRequest Request)
    : ICommand<AnomalyEventResponse>;

public sealed class CreateAnomalyEventCommandValidator
    : AbstractValidator<CreateAnomalyEventCommand>
{
    public CreateAnomalyEventCommandValidator()
    {
        RuleFor(x => x.Request.RuleCode).NotEmpty().MaximumLength(64);
        RuleFor(x => x.Request.EntityType).NotEmpty().MaximumLength(64);
        RuleFor(x => x.Request.EntityId).NotEmpty();
        RuleFor(x => x.Request.Severity).Must(s => s is null
                or Domain.AnomalyEvent.Low or Domain.AnomalyEvent.Medium
                or Domain.AnomalyEvent.High or Domain.AnomalyEvent.Critical)
            .WithMessage("Severity must be LOW, MEDIUM, HIGH or CRITICAL.");
    }
}

public sealed class CreateAnomalyEventCommandHandler
    : IRequestHandler<CreateAnomalyEventCommand, Result<AnomalyEventResponse>>
{
    private readonly IAnomalyEventRepository _anomalies;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public CreateAnomalyEventCommandHandler(IAnomalyEventRepository anomalies,
        IUnitOfWork uow, IOutboxWriter outbox, ITenantProvider tenant)
    {
        _anomalies = anomalies;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<AnomalyEventResponse>> Handle(
        CreateAnomalyEventCommand cmd, CancellationToken ct)
    {
        var request = cmd.Request;

        var created = Domain.AnomalyEvent.Create(request.RuleCode, request.EntityType,
            request.EntityId, request.Severity, request.Payload);
        if (created.IsFailure)
        {
            return Result<AnomalyEventResponse>.Failure(created.Error!);
        }

        var anomaly = created.Value!;
        _anomalies.Add(anomaly);

        await _outbox.AddAsync("AnomalyEvent", anomaly.Id, nameof(AnomalyDetected),
            new AnomalyDetected(_tenant.TenantId, anomaly.Id, anomaly.RuleCode,
                anomaly.EntityType, anomaly.EntityId, anomaly.Severity,
                DateTimeOffset.UtcNow), ct);

        await _uow.SaveChangesAsync(ct);
        return Result<AnomalyEventResponse>.Success(AnomalyEventResponse.From(anomaly));
    }
}
