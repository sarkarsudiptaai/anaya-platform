using Anaya.Catalog.Domain;

namespace Anaya.Catalog.Application;

public sealed record VariantGroupResponse(Guid Id, string Name, string? Description,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, int Version)
{
    public static VariantGroupResponse From(VariantGroup g) =>
        new(g.Id, g.Name, g.Description, g.CreatedAt, g.UpdatedAt, g.Version);
}

public sealed record CreateVariantGroupRequest(string Name, string? Description);

public sealed record SkuVariantResponse(Guid Id, Guid VariantGroupId, Guid SkuId,
    string AttributeName, string? AttributeValue,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, int Version)
{
    public static SkuVariantResponse From(SkuVariant v) =>
        new(v.Id, v.VariantGroupId, v.SkuId, v.AttributeName, v.AttributeValue,
            v.CreatedAt, v.UpdatedAt, v.Version);
}

public sealed record CreateSkuVariantRequest(Guid SkuId, string AttributeName, string? AttributeValue);
