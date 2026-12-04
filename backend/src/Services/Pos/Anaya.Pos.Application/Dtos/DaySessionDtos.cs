using Anaya.Pos.Domain;

namespace Anaya.Pos.Application;

public sealed record OpenDaySessionRequest(Guid StoreId, Guid TillId, Guid OpenedBy,
    decimal OpeningCash);

public sealed record CloseDaySessionRequest(decimal ClosingCash);

public sealed record DaySessionResponse(Guid Id, Guid StoreId, Guid TillId, Guid OpenedBy,
    DateTimeOffset OpenedAt, decimal OpeningCash, string Status, DateTimeOffset? ClosedAt,
    decimal? ClosingCash, decimal? ExpectedCash, decimal? Variance,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, int Version)
{
    public static DaySessionResponse From(DaySession e) => new(e.Id, e.StoreId, e.TillId,
        e.OpenedBy, e.OpenedAt, e.OpeningCash, e.Status, e.ClosedAt, e.ClosingCash,
        e.ExpectedCash, e.Variance, e.CreatedAt, e.UpdatedAt, e.Version);
}
