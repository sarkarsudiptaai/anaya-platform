using Anaya.Production.Domain;

namespace Anaya.Production.Application;

public sealed record ByProductResponse(Guid Id, Guid WoId, Guid SkuId,
    decimal Qty, string Disposal, DateTimeOffset CreatedAt)
{
    public static ByProductResponse From(ByProduct b) =>
        new(b.Id, b.WoId, b.SkuId, b.Qty, b.Disposal, b.CreatedAt);
}

public sealed record RecordByProductRequest(Guid WoId, Guid SkuId,
    decimal Qty, string Disposal);
