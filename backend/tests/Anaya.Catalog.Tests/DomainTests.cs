using Anaya.Catalog.Domain;
using FluentAssertions;
using Xunit;

namespace Anaya.Catalog.Tests;

/// <summary>
/// Pure unit tests for the Catalog domain factories. No database needed.
///
/// Factory signatures VERIFIED against Anaya.Catalog.Domain:
///   Sku.Create(string skuCode, string name, Guid categoryId,
///              Guid? brandId, Guid baseUomId, string makeOrBuy,
///              string? hsnCode, string? barcode) : Result&lt;Sku&gt;
///   SkuUomConversion.Create(Guid skuId, Guid fromUomId,
///                           Guid toUomId, decimal factor) : Result&lt;SkuUomConversion&gt;
///   Category.Create(string code, string name, Guid? parentId)
///   Uom.Create(string code, string name, bool isBase,
///              Guid? baseUomId, decimal? conversionFactor)
///   Brand.Create(string name)
///   TaxSlab.Create(string code, decimal? cgstRate, decimal? sgstRate,
///                  decimal? igstRate, DateOnly? effectiveFrom, DateOnly? effectiveTo)
///   HsnMaster.Create(string hsnCode, string? description, decimal? gstRate)
///   VariantGroup.Create(string name, string? description)
///   SkuVariant.Create(Guid variantGroupId, Guid skuId,
///                     string attributeName, string? attributeValue)
/// Tenant is not a factory argument — the DbContext stamps TenantId on save.
///
/// THE ID FIX (spec §2): every factory must assign a non-empty Guid in its
/// private constructor, so the outbox row written before SaveChanges carries
/// the real aggregate id. In v1 no factory assigned an Id, so
/// CatalogSkuCreated, CatalogCategoryCreated and CatalogUomCreated rows all
/// carried Guid.Empty. The *_Create_AssignsNonEmptyId tests below are the
/// direct proof of that fix — they FAIL against the v1 factories and pass
/// once the Domain build applies it. Two creates must also produce distinct
/// ids (no shared/static Guid).
/// </summary>
public sealed class DomainTests
{
    [Fact]
    public void Sku_Create_WithEmptyCode_FailsValidation()
    {
        var result = Sku.Create("", "Test SKU", Guid.NewGuid(), null, Guid.NewGuid(), "BUY", null, null);

        result.IsFailure.Should().BeTrue();
        result.Error.Should().NotBeNull();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public void Sku_Create_WithInvalidMakeOrBuy_FailsValidation()
    {
        var result = Sku.Create("SKU-001", "Test SKU", Guid.NewGuid(), null, Guid.NewGuid(), "RENT", null, null);

        result.IsFailure.Should().BeTrue();
        result.Error.Should().NotBeNull();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public void Sku_Create_WithValidInput_SucceedsAndIsActive()
    {
        var result = Sku.Create("SKU-001", "Test SKU", Guid.NewGuid(), null, Guid.NewGuid(), "BUY", null, null);

        result.IsSuccess.Should().BeTrue();
        result.Value!.SkuCode.Should().Be("SKU-001");
        result.Value!.IsActive.Should().BeTrue();
    }

    [Fact]
    public void SkuUomConversion_Create_WithZeroFactor_FailsValidation()
    {
        var result = SkuUomConversion.Create(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 0m);

        result.IsFailure.Should().BeTrue();
        result.Error.Should().NotBeNull();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public void SkuUomConversion_Create_WithPositiveFactor_Succeeds()
    {
        var result = SkuUomConversion.Create(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 2.5m);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Factor.Should().Be(2.5m);
    }

    // -- Id fix: every factory assigns a non-empty Guid (spec §2) --------

    [Fact]
    public void Sku_Create_AssignsNonEmptyId()
    {
        var result = Sku.Create("SKU-001", "Test SKU", Guid.NewGuid(), null, Guid.NewGuid(), "BUY", null, null);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Id.Should().NotBe(Guid.Empty);
    }

    [Fact]
    public void Sku_Create_TwoCreates_ProduceDistinctIds()
    {
        var first = Sku.Create("SKU-001", "One", Guid.NewGuid(), null, Guid.NewGuid(), "BUY", null, null).Value!;
        var second = Sku.Create("SKU-002", "Two", Guid.NewGuid(), null, Guid.NewGuid(), "BUY", null, null).Value!;

        first.Id.Should().NotBe(second.Id);
    }

    [Fact]
    public void Category_Create_AssignsNonEmptyId()
    {
        var result = Category.Create("CAT-1", "Test Category", null);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Id.Should().NotBe(Guid.Empty);
    }

    [Fact]
    public void Uom_Create_AssignsNonEmptyId()
    {
        var result = Uom.Create("PCS", "Each", true, null, null);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Id.Should().NotBe(Guid.Empty);
    }

    [Fact]
    public void Brand_Create_AssignsNonEmptyId()
    {
        var result = Brand.Create("Amul");

        result.IsSuccess.Should().BeTrue();
        result.Value!.Id.Should().NotBe(Guid.Empty);
    }

    [Fact]
    public void TaxSlab_Create_AssignsNonEmptyId()
    {
        var result = TaxSlab.Create("GST-18", 9m, 9m, 18m, null, null);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Id.Should().NotBe(Guid.Empty);
    }

    [Fact]
    public void HsnMaster_Create_AssignsNonEmptyId()
    {
        var result = HsnMaster.Create("4901", "Printed books", 5m);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Id.Should().NotBe(Guid.Empty);
    }

    [Fact]
    public void VariantGroup_Create_AssignsNonEmptyId()
    {
        var result = VariantGroup.Create("Size", null);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Id.Should().NotBe(Guid.Empty);
    }

    [Fact]
    public void SkuVariant_Create_AssignsNonEmptyId()
    {
        var result = SkuVariant.Create(Guid.NewGuid(), Guid.NewGuid(), "Size", "100g");

        result.IsSuccess.Should().BeTrue();
        result.Value!.Id.Should().NotBe(Guid.Empty);
    }

    [Fact]
    public void SkuUomConversion_Create_AssignsNonEmptyId()
    {
        var result = SkuUomConversion.Create(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 12m);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Id.Should().NotBe(Guid.Empty);
    }

    // -- Wider factory validation ----------------------------------------

    [Fact]
    public void Category_Create_WithBlankCode_FailsValidation()
    {
        var result = Category.Create("  ", "Test Category", null);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public void Category_Create_WithBlankName_FailsValidation()
    {
        var result = Category.Create("CAT-1", "", null);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public void Uom_Create_WithBlankCode_FailsValidation()
    {
        var result = Uom.Create("", "Each", true, null, null);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public void Uom_Create_WithZeroFactorAndBase_FailsValidation()
    {
        var result = Uom.Create("BOX", "Box", false, Guid.NewGuid(), 0m);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public void Brand_Create_WithBlankName_FailsValidation()
    {
        var result = Brand.Create("   ");

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public void TaxSlab_Create_WithNegativeRate_FailsValidation()
    {
        var result = TaxSlab.Create("GST-18", -1m, 9m, 18m, null, null);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public void TaxSlab_Create_WithEffectiveToBeforeFrom_FailsValidation()
    {
        var result = TaxSlab.Create("GST-18", 9m, 9m, 18m,
            new DateOnly(2024, 6, 1), new DateOnly(2024, 1, 1));

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public void HsnMaster_Create_WithBlankCode_FailsValidation()
    {
        var result = HsnMaster.Create("  ", null, null);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public void HsnMaster_Create_WithNegativeGstRate_FailsValidation()
    {
        var result = HsnMaster.Create("4901", null, -5m);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public void VariantGroup_Create_WithBlankName_FailsValidation()
    {
        var result = VariantGroup.Create("  ", null);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public void SkuVariant_Create_WithBlankAttributeName_FailsValidation()
    {
        var result = SkuVariant.Create(Guid.NewGuid(), Guid.NewGuid(), "  ", "100g");

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public void SkuVariant_Create_WithEmptyIds_FailsValidation()
    {
        var result = SkuVariant.Create(Guid.Empty, Guid.Empty, "Size", "100g");

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public void SkuUomConversion_Create_WithSameFromAndTo_FailsValidation()
    {
        var same = Guid.NewGuid();

        var result = SkuUomConversion.Create(Guid.NewGuid(), same, same, 1m);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public void Sku_Update_WithBlankName_FailsValidation()
    {
        var sku = Sku.Create("SKU-001", "Test SKU", Guid.NewGuid(), null, Guid.NewGuid(), "BUY", null, null).Value!;

        var result = sku.Update("  ", Guid.NewGuid(), null, Guid.NewGuid(), "BUY", null, null);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public void Sku_Deactivate_SetsIsActiveFalse()
    {
        var sku = Sku.Create("SKU-001", "Test SKU", Guid.NewGuid(), null, Guid.NewGuid(), "BUY", null, null).Value!;
        sku.IsActive.Should().BeTrue();

        sku.Deactivate();

        sku.IsActive.Should().BeFalse();
    }
}
