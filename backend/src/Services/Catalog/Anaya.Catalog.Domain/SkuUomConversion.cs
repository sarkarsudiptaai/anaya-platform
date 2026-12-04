using Anaya.Shared.Kernel;

namespace Anaya.Catalog.Domain;

/// <summary>
/// How one unit of a product converts to another unit for that product.
/// DDL note: the primary key is the composite (SkuId, FromUomId, ToUomId);
/// Id is a plain column, and the table has no updated_at / version columns,
/// so this entity implements <see cref="IHasTenant"/> and <see cref="IHasCreatedAt"/> only.
/// </summary>
public sealed class SkuUomConversion : IHasTenant, IHasCreatedAt
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid SkuId { get; private set; }
    public Guid FromUomId { get; private set; }
    public Guid ToUomId { get; private set; }
    public decimal Factor { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }

    // EF Core.
    private SkuUomConversion()
    {
    }

    private SkuUomConversion(Guid skuId, Guid fromUomId, Guid toUomId, decimal factor)
    {
        Id = Guid.NewGuid();
        SkuId = skuId;
        FromUomId = fromUomId;
        ToUomId = toUomId;
        Factor = factor;
    }

    public static Result<SkuUomConversion> Create(Guid skuId, Guid fromUomId, Guid toUomId, decimal factor)
    {
        if (skuId == Guid.Empty || fromUomId == Guid.Empty || toUomId == Guid.Empty)
        {
            return Result<SkuUomConversion>.Failure(Errors.Validation("SkuId, FromUomId and ToUomId are required."));
        }

        if (fromUomId == toUomId)
        {
            return Result<SkuUomConversion>.Failure(Errors.Validation("FromUomId and ToUomId must be different units."));
        }

        if (factor <= 0)
        {
            return Result<SkuUomConversion>.Failure(Errors.Validation("Factor must be greater than zero."));
        }

        return Result<SkuUomConversion>.Success(new SkuUomConversion(skuId, fromUomId, toUomId, factor));
    }
}
