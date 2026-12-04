using Anaya.Finance.Domain;

namespace Anaya.Finance.Application;

public sealed record CreateSettlementRequest(DateOnly SettlementDate, string Method,
    decimal Amount);

public sealed record SettlementResponse(Guid Id, DateOnly SettlementDate, string Method,
    decimal Amount, string Status, bool Reconciled,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, int Version)
{
    public static SettlementResponse From(Settlement e) => new(e.Id, e.SettlementDate,
        e.Method, e.Amount, e.Status, e.Reconciled, e.CreatedAt, e.UpdatedAt, e.Version);
}
