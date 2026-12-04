using Anaya.Exceptions.Application.Cqrs;
using Anaya.Exceptions.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Exceptions.Application.Commands.AuditEvents;

/// <summary>
/// Appends one audit row (RQ-53): who did what to which record. The actor
/// is the person who acted (the JWT sub claim, passed in by the caller).
/// Audit rows are never edited or deleted, and no outbox event is emitted
/// for them — an audit event IS the record.
/// </summary>
public sealed record RecordAuditEventCommand(RecordAuditEventRequest Request)
    : ICommand<AuditEventResponse>;

public sealed class RecordAuditEventCommandValidator
    : AbstractValidator<RecordAuditEventCommand>
{
    public RecordAuditEventCommandValidator()
    {
        RuleFor(x => x.Request.ActorId).NotEmpty();
        RuleFor(x => x.Request.Action).NotEmpty().MaximumLength(128);
        RuleFor(x => x.Request.EntityType).NotEmpty().MaximumLength(64);
        RuleFor(x => x.Request.EntityId).NotEmpty();
    }
}

public sealed class RecordAuditEventCommandHandler
    : IRequestHandler<RecordAuditEventCommand, Result<AuditEventResponse>>
{
    private readonly IAuditEventRepository _auditEvents;
    private readonly IUnitOfWork _uow;

    public RecordAuditEventCommandHandler(IAuditEventRepository auditEvents,
        IUnitOfWork uow)
    {
        _auditEvents = auditEvents;
        _uow = uow;
    }

    public async Task<Result<AuditEventResponse>> Handle(
        RecordAuditEventCommand cmd, CancellationToken ct)
    {
        var request = cmd.Request;

        var created = Domain.AuditEvent.Create(request.ActorId, request.Action,
            request.EntityType, request.EntityId, request.BeforePayload,
            request.AfterPayload);
        if (created.IsFailure)
        {
            return Result<AuditEventResponse>.Failure(created.Error!);
        }

        var auditEvent = created.Value!;
        _auditEvents.Add(auditEvent);

        await _uow.SaveChangesAsync(ct);
        return Result<AuditEventResponse>.Success(AuditEventResponse.From(auditEvent));
    }
}
