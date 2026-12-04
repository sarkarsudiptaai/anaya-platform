using Anaya.Exceptions.Domain;

namespace Anaya.Exceptions.Application;

public sealed record RecordAuditEventRequest(Guid ActorId, string Action,
    string EntityType, Guid EntityId, string? BeforePayload, string? AfterPayload);

public sealed record AuditEventResponse(Guid Id, Guid ActorId, string Action,
    string EntityType, Guid EntityId, string? BeforePayload, string? AfterPayload,
    DateTimeOffset CreatedAt)
{
    public static AuditEventResponse From(AuditEvent e) => new(e.Id, e.ActorId, e.Action,
        e.EntityType, e.EntityId, e.BeforePayload, e.AfterPayload, e.CreatedAt);
}
