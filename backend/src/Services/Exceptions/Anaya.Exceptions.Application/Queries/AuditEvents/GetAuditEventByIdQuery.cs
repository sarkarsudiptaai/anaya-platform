using Anaya.Exceptions.Application.Cqrs;
using Anaya.Exceptions.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Exceptions.Application.Queries.AuditEvents;

public sealed record GetAuditEventByIdQuery(Guid AuditEventId)
    : IQuery<AuditEventResponse>;

public sealed class GetAuditEventByIdQueryValidator
    : AbstractValidator<GetAuditEventByIdQuery>
{
    public GetAuditEventByIdQueryValidator()
    {
        RuleFor(x => x.AuditEventId).NotEmpty();
    }
}

public sealed class GetAuditEventByIdQueryHandler
    : IRequestHandler<GetAuditEventByIdQuery, Result<AuditEventResponse>>
{
    private readonly IAuditEventRepository _auditEvents;

    public GetAuditEventByIdQueryHandler(IAuditEventRepository auditEvents)
    {
        _auditEvents = auditEvents;
    }

    public async Task<Result<AuditEventResponse>> Handle(
        GetAuditEventByIdQuery query, CancellationToken ct)
    {
        var auditEvent = await _auditEvents.GetByIdAsync(query.AuditEventId, ct);
        if (auditEvent is null)
        {
            return Result<AuditEventResponse>.Failure(
                Errors.NotFound("AuditEvent"));
        }

        return Result<AuditEventResponse>.Success(AuditEventResponse.From(auditEvent));
    }
}
