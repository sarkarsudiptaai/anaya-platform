using Anaya.Pos.Domain;

namespace Anaya.Pos.Application;

public sealed record VoidResponse(Guid Id, Guid SaleId, string ReasonCode, Guid VoidedBy,
    Guid ApprovedBy, DateTimeOffset VoidedAt, DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt, int Version)
{
    public static VoidResponse From(Domain.Void e) => new(e.Id, e.SaleId, e.ReasonCode,
        e.VoidedBy, e.ApprovedBy, e.VoidedAt, e.CreatedAt, e.UpdatedAt, e.Version);
}
