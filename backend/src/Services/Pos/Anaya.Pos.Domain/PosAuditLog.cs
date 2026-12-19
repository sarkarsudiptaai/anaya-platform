using Anaya.Shared.Kernel;

namespace Anaya.Pos.Domain;

/// <summary>
/// Append-only record of a sensitive POS action (Slice 3, S-E2.2): day
/// open/re-open/close (incl. override), sale void, sync-conflict resolution.
/// Both actors are recorded when a manager override/approval was involved.
/// There is deliberately no update or delete path — the API only reads it,
/// queryable by store and cashier. Not IAuditable: the row IS the audit.
/// </summary>
public sealed class PosAuditLog : IHasTenant, IHasCreatedAt
{
    public const string DayOpened = "DAY_OPENED";
    public const string DayReopened = "DAY_REOPENED";
    public const string DayClosed = "DAY_CLOSED";
    public const string DayCloseOverride = "DAY_CLOSE_OVERRIDE";
    public const string SaleVoided = "SALE_VOIDED";
    public const string SyncConflictResolved = "SYNC_CONFLICT_RESOLVED";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid? StoreId { get; private set; }
    public Guid? TillId { get; private set; }
    public Guid ActorId { get; private set; }
    public Guid? ApproverId { get; private set; }
    public string Action { get; private set; } = string.Empty;
    public string EntityType { get; private set; } = string.Empty;
    public Guid EntityId { get; private set; }
    public string? Reason { get; private set; }
    public string? Details { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }

    // EF Core.
    private PosAuditLog()
    {
    }

    public static Result<PosAuditLog> Create(Guid? storeId, Guid? tillId, Guid actorId,
        Guid? approverId, string action, string entityType, Guid entityId,
        string? reason, string? details)
    {
        if (actorId == Guid.Empty)
        {
            return Result<PosAuditLog>.Failure(Errors.Validation("ActorId is required."));
        }

        if (string.IsNullOrWhiteSpace(action) || string.IsNullOrWhiteSpace(entityType)
            || entityId == Guid.Empty)
        {
            return Result<PosAuditLog>.Failure(
                Errors.Validation("Action, EntityType and EntityId are required."));
        }

        return Result<PosAuditLog>.Success(new PosAuditLog
        {
            Id = Guid.NewGuid(),
            StoreId = storeId,
            TillId = tillId,
            ActorId = actorId,
            ApproverId = approverId,
            Action = action.Trim(),
            EntityType = entityType.Trim(),
            EntityId = entityId,
            Reason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim(),
            Details = string.IsNullOrWhiteSpace(details) ? null : details.Trim(),
        });
    }
}
