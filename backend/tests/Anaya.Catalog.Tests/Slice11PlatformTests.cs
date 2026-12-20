using Anaya.Catalog.Domain;
using FluentAssertions;
using Xunit;

namespace Anaya.Catalog.Tests;

/// <summary>Slice 11 catalog platform facts (E9). Pure, no database.</summary>
public sealed class Slice11PlatformTests
{
    [Fact]
    public void Attribute_TypedValidationAndRequired()
    {
        var def = AttributeDefinition.Create("SKU", "fabric", "Fabric", "ENUM", true, true,
            new[] { "Cotton", "Silk" }, 0).Value!;
        AttributeEngine.Validate(def, "Cotton").IsSuccess.Should().BeTrue();
        AttributeEngine.Validate(def, "Wool").IsFailure.Should().BeTrue();
        AttributeEngine.Validate(def, null).IsFailure.Should().BeTrue(); // required
        var value = AttributeValue.Create(def, Guid.NewGuid(), "Silk").Value!;
        value.DisplayValue.Should().Be("Silk");
        AttributeEngine.MissingRequired(new[] { def }, Array.Empty<AttributeValue>())
            .Should().Contain("fabric");
    }

    [Fact]
    public void TaxRateResolver_TenantOverrideWins_FailClosedUnknown()
    {
        var over = HsnTenantRate.Create("6109", 5m, 0m, new DateOnly(2026, 4, 1), null, null).Value!;
        var global = HsnMaster.Create("6109", "T-shirts", 12m).Value!;
        var resolved = TaxRateResolver.Resolve("6109", new DateOnly(2026, 12, 20),
            new[] { over }, Array.Empty<TaxSlab>(), global).Value!;
        resolved.GstRate.Should().Be(5m);
        resolved.Source.Should().Be("TENANT_OVERRIDE");
        var before = TaxRateResolver.Resolve("6109", new DateOnly(2026, 1, 1),
            new[] { over }, Array.Empty<TaxSlab>(), global).Value!;
        before.GstRate.Should().Be(12m);
        TaxRateResolver.Resolve("9999", new DateOnly(2026, 12, 20),
            Array.Empty<HsnTenantRate>(), Array.Empty<TaxSlab>(), null).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void TaxSlab_UpdateAndEndDate()
    {
        var slab = TaxSlab.Create("GST18", 9m, 9m, 18m, new DateOnly(2026, 4, 1), null).Value!;
        slab.UpdateRates(6m, 6m, 12m).IsSuccess.Should().BeTrue();
        slab.IgstRate.Should().Be(12m);
        slab.EndDate(new DateOnly(2026, 3, 31)).IsFailure.Should().BeTrue();
        slab.EndDate(new DateOnly(2027, 3, 31)).IsSuccess.Should().BeTrue();
        slab.EffectiveOn(new DateOnly(2027, 4, 1)).Should().BeFalse();
    }

    [Fact]
    public void UomPolicy_FractionalAndConversion()
    {
        var sku = Guid.NewGuid(); var each = Guid.NewGuid(); var caseUom = Guid.NewGuid();
        var policy = SkuUomPolicy.Create(sku, each, caseUom, each, false, null).Value!;
        policy.ValidateSaleQty(1.5m).IsFailure.Should().BeTrue();
        policy.ValidateSaleQty(2m).IsSuccess.Should().BeTrue();
        var conversion = SkuUomConversion.Create(sku, caseUom, each, 12m).Value!;
        UomConverter.Convert(2m, caseUom, each, new[] { conversion }).Value.Should().Be(24m);
        UomConverter.Convert(24m, each, caseUom, new[] { conversion }).Value.Should().Be(2m);
        UomConverter.Convert(1m, each, Guid.NewGuid(), new[] { conversion }).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void VariantMatrix_CartesianWithCap()
    {
        var axes = new[]
        {
            new VariantMatrixEngine.Axis("Size", new[] { "S", "M", "L" }),
            new VariantMatrixEngine.Axis("Colour", new[] { "Red", "Blue" }),
        };
        var children = VariantMatrixEngine.Generate(axes).Value!;
        children.Should().HaveCount(6);
        children.Select(c => c.SkuCodeSuffix).Should().Contain("M-RED");
        VariantMatrixEngine.Generate(axes, maxChildren: 5).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Kit_ExplosionAndCycleGuard()
    {
        var kit = Guid.NewGuid(); var a = Guid.NewGuid(); var b = Guid.NewGuid();
        var components = new[]
        {
            KitComponent.Create(kit, a, 2m).Value!,
            KitComponent.Create(kit, b, 1m).Value!,
        };
        var exploded = KitEngine.Explode(kit, 3m, components).Value!;
        exploded.Single(x => x.SkuId == a).Qty.Should().Be(6m);
        var cyclic = components.Append(KitComponent.Create(a, kit, 1m).Value!).ToList();
        KitEngine.Explode(kit, 1m, cyclic).IsFailure.Should().BeTrue();
        KitComponent.Create(kit, kit, 1m).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void SkuLifecycle_DiscontinuedUnsellableButReturnable()
    {
        var sku = Sku.Create("SKU-1", "Item", Guid.NewGuid(), null, Guid.NewGuid(), "BUY", "6109", null).Value!;
        sku.IsSellable.Should().BeTrue();
        sku.SetLifecycle("DISCONTINUED").IsSuccess.Should().BeTrue();
        sku.IsSellable.Should().BeFalse();
        sku.IsReturnable.Should().BeTrue();
        sku.SetLifecycle("NOPE").IsFailure.Should().BeTrue();
    }
}
