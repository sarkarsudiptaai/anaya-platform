using Anaya.Shared.Kernel;

namespace Anaya.Exceptions.Domain;

/// <summary>
/// An append-only audit trail row (RQ-53): who did what to which record.
/// The DDL carries no updated_at and no version, so a row is never
/// changed, only added. Before/after payloads are the caller's JSON
/// documents (the Domain never parses JSON); either may be absent.
/// </summary>
public sealed class AuditEvent : IHasTenant, IHasCreatedAt
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid ActorId { get; private set; }
    public string Action { get; private set; } = string.Empty;
    public string EntityType { get; private set; } = string.Empty;
    public Guid EntityId { get; private set; }
    public string? BeforePayload { get; private set; }
    public string? AfterPayload { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }

    // EF Core.
    private AuditEvent()
    {
    }

    private AuditEvent(Guid actorId, string action, string entityType,
        Guid entityId, string? beforePayload, string? afterPayload)
    {
        Id = Guid.NewGuid();
        ActorId = actorId;
        Action = action;
        EntityType = entityType;
        EntityId = entityId;
        BeforePayload = beforePayload;
        AfterPayload = afterPayload;
    }

    public static Result<AuditEvent> Create(Guid actorId, string action,
        string entityType, Guid entityId, string? beforePayload,
        string? afterPayload)
    {
        if (actorId == Guid.Empty)
        {
            return Result<AuditEvent>.Failure(Errors.Validation(
                "ActorId is required."));
        }

        if (string.IsNullOrWhiteSpace(action))
        {
            return Result<AuditEvent>.Failure(Errors.Validation(
                "Action is required."));
        }

        if (string.IsNullOrWhiteSpace(entityType))
        {
            return Result<AuditEvent>.Failure(Errors.Validation(
                "EntityType is required."));
        }

        if (entityId == Guid.Empty)
        {
            return Result<AuditEvent>.Failure(Errors.Validation(
                "EntityId is required."));
        }

        return Result<AuditEvent>.Success(new AuditEvent(
            actorId, action.Trim(), entityType.Trim(), entityId,
            beforePayload, afterPayload));
    }
}
