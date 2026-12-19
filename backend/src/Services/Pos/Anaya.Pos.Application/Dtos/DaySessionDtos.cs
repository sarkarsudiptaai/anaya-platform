using Anaya.Pos.Domain;

namespace Anaya.Pos.Application;

/// <summary>Actor identity is NOT in the body (Slice 3, S-E2.1): OpenedBy is
/// the JWT sub. ReopenReason is required only for a supervised re-open of a
/// closed session for the same till + business date, with a manager approver
/// token in the X-Approver-Authorization header.</summary>
public sealed record OpenDaySessionRequest(Guid StoreId, Guid TillId,
    decimal OpeningCash, string? ReopenReason = null);

/// <summary>ForceCloseReason + approver token override the close guards
/// (drafts / queued offline documents / open conflicts, S-E5.2).</summary>
/// <summary>Blind close (S-E5.6): ClosingCash is the counted figure —
/// expected cash is never sent by or shown to the cashier before the
/// count. Denominations is a JSON map denomination→count; the server
/// verifies it sums to ClosingCash when supplied. Variance beyond the
/// threshold needs VarianceReason + manager approver.</summary>
public sealed record CloseDaySessionRequest(decimal ClosingCash,
    string? ForceCloseReason = null, string? Denominations = null,
    string? VarianceReason = null);

public sealed record DaySessionResponse(Guid Id, Guid StoreId, Guid TillId, Guid OpenedBy,
    DateOnly BusinessDate, Guid? ClosedBy, string? CloseOverrideReason,
    Guid? CloseApprovedBy, Guid? ReopenOfSessionId, string? ReopenReason,
    Guid? ReopenApprovedBy,
    DateTimeOffset OpenedAt, decimal OpeningCash, string Status, DateTimeOffset? ClosedAt,
    decimal? ClosingCash, decimal? ExpectedCash, decimal? Variance,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, int Version,
    string? DenominationCount = null, string? VarianceReason = null,
    Guid? VarianceApprovedBy = null, long? ZNumber = null)
{
    public static DaySessionResponse From(DaySession e) => new(e.Id, e.StoreId, e.TillId,
        e.OpenedBy, e.BusinessDate, e.ClosedBy, e.CloseOverrideReason, e.CloseApprovedBy,
        e.ReopenOfSessionId, e.ReopenReason, e.ReopenApprovedBy,
        e.OpenedAt, e.OpeningCash, e.Status, e.ClosedAt, e.ClosingCash,
        e.ExpectedCash, e.Variance, e.CreatedAt, e.UpdatedAt, e.Version,
        e.DenominationCount, e.VarianceReason, e.VarianceApprovedBy, e.ZNumber);
}

public sealed record PosAuditLogResponse(Guid Id, Guid? StoreId, Guid? TillId,
    Guid ActorId, Guid? ApproverId, string Action, string EntityType, Guid EntityId,
    string? Reason, string? Details, DateTimeOffset CreatedAt)
{
    public static PosAuditLogResponse From(PosAuditLog e) => new(e.Id, e.StoreId, e.TillId,
        e.ActorId, e.ApproverId, e.Action, e.EntityType, e.EntityId, e.Reason, e.Details,
        e.CreatedAt);
}
