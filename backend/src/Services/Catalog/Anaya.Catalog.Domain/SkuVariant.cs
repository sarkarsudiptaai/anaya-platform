using Anaya.Shared.Kernel;

namespace Anaya.Catalog.Domain;

/// <summary>One variant of a product, with the attribute that makes it different.</summary>
public sealed class SkuVariant : IAuditable
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid VariantGroupId { get; private set; }
    public Guid SkuId { get; private set; }
    public string AttributeName { get; private set; } = string.Empty;
    public string? AttributeValue { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // EF Core.
    private SkuVariant()
    {
    }

    private SkuVariant(Guid variantGroupId, Guid skuId, string attributeName, string? attributeValue)
    {
        Id = Guid.NewGuid();
        VariantGroupId = variantGroupId;
        SkuId = skuId;
        AttributeName = attributeName;
        AttributeValue = attributeValue;
    }

    public static Result<SkuVariant> Create(Guid variantGroupId, Guid skuId, string attributeName, string? attributeValue)
    {
        if (variantGroupId == Guid.Empty || skuId == Guid.Empty)
        {
            return Result<SkuVariant>.Failure(Errors.Validation("VariantGroupId and SkuId are required."));
        }

        if (string.IsNullOrWhiteSpace(attributeName))
        {
            return Result<SkuVariant>.Failure(Errors.Validation("AttributeName is required."));
        }

        return Result<SkuVariant>.Success(new SkuVariant(variantGroupId, skuId, attributeName.Trim(),
            string.IsNullOrWhiteSpace(attributeValue) ? null : attributeValue.Trim()));
    }
}
