using Anaya.Production.Domain;

namespace Anaya.Production.Application;

public sealed record SubcontractOrderResponse(Guid Id, Guid SubcontractorId, Guid WoId,
    decimal Qty, string Status, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, int Version)
{
    public static SubcontractOrderResponse From(SubcontractOrder o) =>
        new(o.Id, o.SubcontractorId, o.WoId, o.Qty, o.Status, o.CreatedAt, o.UpdatedAt, o.Version);
}

public sealed record CreateSubcontractOrderRequest(Guid SubcontractorId, Guid WoId, decimal Qty);
