using Anaya.Planning.Domain;

namespace Anaya.Planning.Application;

public sealed record CreateAssortmentRequest(Guid StoreId, Guid SkuId,
    DateOnly EffectiveFrom);

public sealed record UpdateAssortmentRequest(DateOnly EffectiveFrom);

public sealed record AssortmentResponse(Guid Id, Guid StoreId, Guid SkuId,
    string Status, DateOnly EffectiveFrom,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, int Version)
{
    public static AssortmentResponse From(Assortment e) => new(e.Id, e.StoreId,
        e.SkuId, e.Status, e.EffectiveFrom, e.CreatedAt, e.UpdatedAt, e.Version);
}
