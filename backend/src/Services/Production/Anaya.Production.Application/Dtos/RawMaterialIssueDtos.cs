using Anaya.Production.Domain;

namespace Anaya.Production.Application;

public sealed record RawMaterialIssueResponse(Guid Id, Guid WoId, Guid RawSkuId,
    decimal QtyIssued, Guid? IssuedBy, DateTimeOffset CreatedAt)
{
    public static RawMaterialIssueResponse From(RawMaterialIssue i) =>
        new(i.Id, i.WoId, i.RawSkuId, i.QtyIssued, i.IssuedBy, i.CreatedAt);
}

public sealed record IssueRawMaterialRequest(Guid WoId, Guid RawSkuId,
    decimal QtyIssued, Guid? IssuedBy);
