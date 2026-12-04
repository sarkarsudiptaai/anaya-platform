using Anaya.Catalog.Application;
using Anaya.Catalog.Application.Commands.Brands;
using Anaya.Catalog.Application.Commands.Categories;
using Anaya.Catalog.Application.Commands.HsnMasters;
using Anaya.Catalog.Application.Commands.Skus;
using Anaya.Catalog.Application.Commands.TaxSlabs;
using Anaya.Catalog.Application.Commands.Uoms;
using Anaya.Catalog.Application.Commands.Variants;
using Anaya.Catalog.Application.Queries.Brands;
using Anaya.Catalog.Application.Queries.Categories;
using Anaya.Catalog.Application.Queries.HsnMasters;
using Anaya.Catalog.Application.Queries.Skus;
using Anaya.Catalog.Application.Queries.TaxSlabs;
using Anaya.Catalog.Application.Queries.Uoms;
using Anaya.Catalog.Application.Queries.Variants;
using Anaya.Shared.Kernel;
using FluentAssertions;
using Xunit;

namespace Anaya.Catalog.Tests;

/// <summary>
/// Pure unit tests for the FluentValidation validators, one per command and
/// query. Validators are exercised directly (Validate(command)); in the
/// running service the ValidationBehavior pipeline (blueprint section 4) is
/// what guarantees they run before any handler logic. No database needed.
///
/// VERIFIED validator surface (read from Anaya.Catalog.Application on
/// 2026-12-04): one validator per command/query, same file as its
/// command/query, named {Command}Validator / {Query}Validator. Commands
/// wrap a *Request record, so rules on request fields report their
/// PropertyName as "Request.&lt;field&gt;" (e.g. "Request.SkuCode") —
/// that is the name these tests assert for nested rules; top-level ids
/// (SkuId, CategoryId, ...) and paging ("Paging.Page", "Paging.PageSize")
/// keep their own names.
/// Rules verified: required strings non-empty, GUIDs non-empty, MakeOrBuy
/// MAKE or BUY, conversion factor greater than zero, tax rates not
/// negative, EffectiveTo not before EffectiveFrom, list paging Page &gt;= 1
/// and PageSize 1..100. Uniqueness is NOT a validator rule — the handler
/// checks it against the repository (blueprint section 5).
/// </summary>
public sealed class ValidatorTests
{
    // -- Sku commands ----------------------------------------------------

    [Fact]
    public void CreateSku_Valid_Passes()
    {
        var validator = new CreateSkuCommandValidator();

        var result = validator.Validate(new CreateSkuCommand(
            new CreateSkuRequest(
                SkuCode: "SKU-001",
                Name: "Colgate 100g",
                CategoryId: Guid.NewGuid(),
                BrandId: null,
                BaseUomId: Guid.NewGuid(),
                MakeOrBuy: "BUY",
                HsnCode: null,
                Barcode: null)));

        result.IsValid.Should().BeTrue();
        result.Errors.Should().BeEmpty();
    }

    [Fact]
    public void CreateSku_BlankCode_FailsOnSkuCode()
    {
        var validator = new CreateSkuCommandValidator();

        var result = validator.Validate(new CreateSkuCommand(
            new CreateSkuRequest(
                SkuCode: "  ",
                Name: "Colgate 100g",
                CategoryId: Guid.NewGuid(),
                BrandId: null,
                BaseUomId: Guid.NewGuid(),
                MakeOrBuy: "BUY",
                HsnCode: null,
                Barcode: null)));

        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(e => e.PropertyName == "Request.SkuCode");
    }

    [Fact]
    public void CreateSku_BadMakeOrBuy_FailsOnMakeOrBuy()
    {
        var validator = new CreateSkuCommandValidator();

        var result = validator.Validate(new CreateSkuCommand(
            new CreateSkuRequest(
                SkuCode: "SKU-001",
                Name: "Colgate 100g",
                CategoryId: Guid.NewGuid(),
                BrandId: null,
                BaseUomId: Guid.NewGuid(),
                MakeOrBuy: "RENT",
                HsnCode: null,
                Barcode: null)));

        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(e => e.PropertyName == "Request.MakeOrBuy");
    }

    [Fact]
    public void CreateSku_EmptyCategoryId_FailsOnCategoryId()
    {
        var validator = new CreateSkuCommandValidator();

        var result = validator.Validate(new CreateSkuCommand(
            new CreateSkuRequest(
                SkuCode: "SKU-001",
                Name: "Colgate 100g",
                CategoryId: Guid.Empty,
                BrandId: null,
                BaseUomId: Guid.NewGuid(),
                MakeOrBuy: "BUY",
                HsnCode: null,
                Barcode: null)));

        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(e => e.PropertyName == "Request.CategoryId");
    }

    [Fact]
    public void UpdateSku_Valid_Passes()
    {
        var validator = new UpdateSkuCommandValidator();

        var result = validator.Validate(new UpdateSkuCommand(
            Guid.NewGuid(),
            new UpdateSkuRequest("Colgate 200g", Guid.NewGuid(), null,
                Guid.NewGuid(), "MAKE", null, null)));

        result.IsValid.Should().BeTrue();
        result.Errors.Should().BeEmpty();
    }

    [Fact]
    public void UpdateSku_EmptySkuId_FailsOnSkuId()
    {
        var validator = new UpdateSkuCommandValidator();

        var result = validator.Validate(new UpdateSkuCommand(
            Guid.Empty,
            new UpdateSkuRequest("Colgate 200g", Guid.NewGuid(), null,
                Guid.NewGuid(), "BUY", null, null)));

        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(e => e.PropertyName == "SkuId");
    }

    [Fact]
    public void DeactivateSku_Valid_Passes()
    {
        var validator = new DeactivateSkuCommandValidator();

        var result = validator.Validate(new DeactivateSkuCommand(Guid.NewGuid()));

        result.IsValid.Should().BeTrue();
        result.Errors.Should().BeEmpty();
    }

    [Fact]
    public void DeactivateSku_EmptySkuId_FailsOnSkuId()
    {
        var validator = new DeactivateSkuCommandValidator();

        var result = validator.Validate(new DeactivateSkuCommand(Guid.Empty));

        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(e => e.PropertyName == "SkuId");
    }

    [Fact]
    public void AddSkuUomConversion_Valid_Passes()
    {
        var validator = new AddSkuUomConversionCommandValidator();

        var result = validator.Validate(new AddSkuUomConversionCommand(
            Guid.NewGuid(),
            new CreateSkuUomConversionRequest(Guid.NewGuid(), Guid.NewGuid(), 12m)));

        result.IsValid.Should().BeTrue();
        result.Errors.Should().BeEmpty();
    }

    [Fact]
    public void AddSkuUomConversion_ZeroFactor_FailsOnFactor()
    {
        var validator = new AddSkuUomConversionCommandValidator();

        var result = validator.Validate(new AddSkuUomConversionCommand(
            Guid.NewGuid(),
            new CreateSkuUomConversionRequest(Guid.NewGuid(), Guid.NewGuid(), 0m)));

        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(e => e.PropertyName == "Request.Factor");
    }

    [Fact]
    public void AddSkuUomConversion_SameFromAndTo_Fails()
    {
        var validator = new AddSkuUomConversionCommandValidator();
        var same = Guid.NewGuid();

        var result = validator.Validate(new AddSkuUomConversionCommand(
            Guid.NewGuid(),
            new CreateSkuUomConversionRequest(same, same, 12m)));

        result.IsValid.Should().BeFalse();
    }

    // -- Category commands -----------------------------------------------

    [Fact]
    public void CreateCategory_Valid_Passes()
    {
        var validator = new CreateCategoryCommandValidator();

        var result = validator.Validate(new CreateCategoryCommand(
            new CreateCategoryRequest("PERSONAL-CARE", "Personal Care", null)));

        result.IsValid.Should().BeTrue();
        result.Errors.Should().BeEmpty();
    }

    [Fact]
    public void CreateCategory_BlankCode_FailsOnCode()
    {
        var validator = new CreateCategoryCommandValidator();

        var result = validator.Validate(new CreateCategoryCommand(
            new CreateCategoryRequest("", "Personal Care", null)));

        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(e => e.PropertyName == "Request.Code");
    }

    [Fact]
    public void UpdateCategory_Valid_Passes()
    {
        var validator = new UpdateCategoryCommandValidator();

        var result = validator.Validate(new UpdateCategoryCommand(
            Guid.NewGuid(), new UpdateCategoryRequest("Renamed", null)));

        result.IsValid.Should().BeTrue();
        result.Errors.Should().BeEmpty();
    }

    [Fact]
    public void UpdateCategory_BlankName_FailsOnName()
    {
        var validator = new UpdateCategoryCommandValidator();

        var result = validator.Validate(new UpdateCategoryCommand(
            Guid.NewGuid(), new UpdateCategoryRequest("  ", null)));

        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(e => e.PropertyName == "Request.Name");
    }

    [Fact]
    public void DeleteCategory_Valid_Passes()
    {
        var validator = new DeleteCategoryCommandValidator();

        var result = validator.Validate(new DeleteCategoryCommand(Guid.NewGuid()));

        result.IsValid.Should().BeTrue();
        result.Errors.Should().BeEmpty();
    }

    [Fact]
    public void DeleteCategory_EmptyCategoryId_FailsOnCategoryId()
    {
        var validator = new DeleteCategoryCommandValidator();

        var result = validator.Validate(new DeleteCategoryCommand(Guid.Empty));

        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(e => e.PropertyName == "CategoryId");
    }

    // -- Brand commands --------------------------------------------------

    [Fact]
    public void CreateBrand_Valid_Passes()
    {
        var validator = new CreateBrandCommandValidator();

        var result = validator.Validate(new CreateBrandCommand(
            new CreateBrandRequest("Amul")));

        result.IsValid.Should().BeTrue();
        result.Errors.Should().BeEmpty();
    }

    [Fact]
    public void CreateBrand_BlankName_FailsOnName()
    {
        var validator = new CreateBrandCommandValidator();

        var result = validator.Validate(new CreateBrandCommand(
            new CreateBrandRequest("  ")));

        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(e => e.PropertyName == "Request.Name");
    }

    [Fact]
    public void UpdateBrand_Valid_Passes()
    {
        var validator = new UpdateBrandCommandValidator();

        var result = validator.Validate(new UpdateBrandCommand(
            Guid.NewGuid(), new UpdateBrandRequest("New Name")));

        result.IsValid.Should().BeTrue();
        result.Errors.Should().BeEmpty();
    }

    [Fact]
    public void UpdateBrand_EmptyBrandId_FailsOnBrandId()
    {
        var validator = new UpdateBrandCommandValidator();

        var result = validator.Validate(new UpdateBrandCommand(
            Guid.Empty, new UpdateBrandRequest("New Name")));

        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(e => e.PropertyName == "BrandId");
    }

    [Fact]
    public void DeleteBrand_Valid_Passes()
    {
        var validator = new DeleteBrandCommandValidator();

        var result = validator.Validate(new DeleteBrandCommand(Guid.NewGuid()));

        result.IsValid.Should().BeTrue();
        result.Errors.Should().BeEmpty();
    }

    [Fact]
    public void DeleteBrand_EmptyBrandId_FailsOnBrandId()
    {
        var validator = new DeleteBrandCommandValidator();

        var result = validator.Validate(new DeleteBrandCommand(Guid.Empty));

        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(e => e.PropertyName == "BrandId");
    }

    // -- UoM commands ----------------------------------------------------

    [Fact]
    public void CreateUom_Valid_Passes()
    {
        var validator = new CreateUomCommandValidator();

        var result = validator.Validate(new CreateUomCommand(
            new CreateUomRequest("PCS", "Each", true, null, null)));

        result.IsValid.Should().BeTrue();
        result.Errors.Should().BeEmpty();
    }

    [Fact]
    public void CreateUom_BlankCode_FailsOnCode()
    {
        var validator = new CreateUomCommandValidator();

        var result = validator.Validate(new CreateUomCommand(
            new CreateUomRequest("", "Each", true, null, null)));

        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(e => e.PropertyName == "Request.Code");
    }

    [Fact]
    public void CreateUom_ZeroFactorWithBase_FailsOnConversionFactor()
    {
        var validator = new CreateUomCommandValidator();

        var result = validator.Validate(new CreateUomCommand(
            new CreateUomRequest("BOX", "Box", false, Guid.NewGuid(), 0m)));

        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(e => e.PropertyName == "Request.ConversionFactor");
    }

    [Fact]
    public void UpdateUom_Valid_Passes()
    {
        var validator = new UpdateUomCommandValidator();

        var result = validator.Validate(new UpdateUomCommand(
            Guid.NewGuid(), new UpdateUomRequest("Piece", true, null, null)));

        result.IsValid.Should().BeTrue();
        result.Errors.Should().BeEmpty();
    }

    [Fact]
    public void UpdateUom_EmptyUomId_FailsOnUomId()
    {
        var validator = new UpdateUomCommandValidator();

        var result = validator.Validate(new UpdateUomCommand(
            Guid.Empty, new UpdateUomRequest("Piece", true, null, null)));

        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(e => e.PropertyName == "UomId");
    }

    [Fact]
    public void DeleteUom_Valid_Passes()
    {
        var validator = new DeleteUomCommandValidator();

        var result = validator.Validate(new DeleteUomCommand(Guid.NewGuid()));

        result.IsValid.Should().BeTrue();
        result.Errors.Should().BeEmpty();
    }

    [Fact]
    public void DeleteUom_EmptyUomId_FailsOnUomId()
    {
        var validator = new DeleteUomCommandValidator();

        var result = validator.Validate(new DeleteUomCommand(Guid.Empty));

        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(e => e.PropertyName == "UomId");
    }

    // -- Tax slab / HSN commands -----------------------------------------

    [Fact]
    public void CreateTaxSlab_Valid_Passes()
    {
        var validator = new CreateTaxSlabCommandValidator();

        var result = validator.Validate(new CreateTaxSlabCommand(
            new CreateTaxSlabRequest("GST-18", 9m, 9m, 18m,
                new DateOnly(2024, 1, 1), null)));

        result.IsValid.Should().BeTrue();
        result.Errors.Should().BeEmpty();
    }

    [Fact]
    public void CreateTaxSlab_NegativeRate_FailsOnRate()
    {
        var validator = new CreateTaxSlabCommandValidator();

        var result = validator.Validate(new CreateTaxSlabCommand(
            new CreateTaxSlabRequest("GST-18", -1m, 9m, 18m, null, null)));

        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(e => e.PropertyName == "Request.CgstRate");
    }

    [Fact]
    public void CreateTaxSlab_EffectiveToBeforeFrom_Fails()
    {
        var validator = new CreateTaxSlabCommandValidator();

        var result = validator.Validate(new CreateTaxSlabCommand(
            new CreateTaxSlabRequest("GST-18", 9m, 9m, 18m,
                new DateOnly(2024, 6, 1), new DateOnly(2024, 1, 1))));

        result.IsValid.Should().BeFalse();
    }

    [Fact]
    public void CreateHsnMaster_Valid_Passes()
    {
        var validator = new CreateHsnMasterCommandValidator();

        var result = validator.Validate(new CreateHsnMasterCommand(
            new CreateHsnMasterRequest("4901", "Printed books", 5m)));

        result.IsValid.Should().BeTrue();
        result.Errors.Should().BeEmpty();
    }

    [Fact]
    public void CreateHsnMaster_BlankCode_FailsOnHsnCode()
    {
        var validator = new CreateHsnMasterCommandValidator();

        var result = validator.Validate(new CreateHsnMasterCommand(
            new CreateHsnMasterRequest("  ", null, null)));

        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(e => e.PropertyName == "Request.HsnCode");
    }

    [Fact]
    public void CreateHsnMaster_NegativeGstRate_FailsOnGstRate()
    {
        var validator = new CreateHsnMasterCommandValidator();

        var result = validator.Validate(new CreateHsnMasterCommand(
            new CreateHsnMasterRequest("4901", null, -5m)));

        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(e => e.PropertyName == "Request.GstRate");
    }

    // -- Variant commands ------------------------------------------------

    [Fact]
    public void CreateVariantGroup_Valid_Passes()
    {
        var validator = new CreateVariantGroupCommandValidator();

        var result = validator.Validate(new CreateVariantGroupCommand(
            new CreateVariantGroupRequest("Size", null)));

        result.IsValid.Should().BeTrue();
        result.Errors.Should().BeEmpty();
    }

    [Fact]
    public void CreateVariantGroup_BlankName_FailsOnName()
    {
        var validator = new CreateVariantGroupCommandValidator();

        var result = validator.Validate(new CreateVariantGroupCommand(
            new CreateVariantGroupRequest("", null)));

        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(e => e.PropertyName == "Request.Name");
    }

    [Fact]
    public void CreateSkuVariant_Valid_Passes()
    {
        var validator = new CreateSkuVariantCommandValidator();

        var result = validator.Validate(new CreateSkuVariantCommand(
            Guid.NewGuid(),
            new CreateSkuVariantRequest(Guid.NewGuid(), "Size", "100g")));

        result.IsValid.Should().BeTrue();
        result.Errors.Should().BeEmpty();
    }

    [Fact]
    public void CreateSkuVariant_BlankAttributeName_FailsOnAttributeName()
    {
        var validator = new CreateSkuVariantCommandValidator();

        var result = validator.Validate(new CreateSkuVariantCommand(
            Guid.NewGuid(),
            new CreateSkuVariantRequest(Guid.NewGuid(), "  ", "100g")));

        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(e => e.PropertyName == "Request.AttributeName");
    }

    [Fact]
    public void CreateSkuVariant_EmptySkuId_FailsOnSkuId()
    {
        var validator = new CreateSkuVariantCommandValidator();

        var result = validator.Validate(new CreateSkuVariantCommand(
            Guid.NewGuid(),
            new CreateSkuVariantRequest(Guid.Empty, "Size", "100g")));

        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(e => e.PropertyName == "Request.SkuId");
    }

    // -- Query validators ------------------------------------------------

    [Fact]
    public void GetSkuById_EmptyId_FailsOnSkuId()
    {
        var validator = new GetSkuByIdQueryValidator();

        var result = validator.Validate(new GetSkuByIdQuery(Guid.Empty));

        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(e => e.PropertyName == "SkuId");
    }

    [Fact]
    public void GetCategoryById_EmptyId_FailsOnCategoryId()
    {
        var validator = new GetCategoryByIdQueryValidator();

        var result = validator.Validate(new GetCategoryByIdQuery(Guid.Empty));

        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(e => e.PropertyName == "CategoryId");
    }

    [Fact]
    public void GetBrandById_EmptyId_FailsOnBrandId()
    {
        var validator = new GetBrandByIdQueryValidator();

        var result = validator.Validate(new GetBrandByIdQuery(Guid.Empty));

        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(e => e.PropertyName == "BrandId");
    }

    [Fact]
    public void GetUomById_EmptyId_FailsOnUomId()
    {
        var validator = new GetUomByIdQueryValidator();

        var result = validator.Validate(new GetUomByIdQuery(Guid.Empty));

        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(e => e.PropertyName == "UomId");
    }

    [Fact]
    public void GetTaxSlabById_EmptyId_FailsOnTaxSlabId()
    {
        var validator = new GetTaxSlabByIdQueryValidator();

        var result = validator.Validate(new GetTaxSlabByIdQuery(Guid.Empty));

        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(e => e.PropertyName == "TaxSlabId");
    }

    [Fact]
    public void ListSkuUomConversions_EmptySkuId_FailsOnSkuId()
    {
        var validator = new ListSkuUomConversionsQueryValidator();

        var result = validator.Validate(new ListSkuUomConversionsQuery(
            Guid.Empty, new PaginationParams(1, 20)));

        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(e => e.PropertyName == "SkuId");
    }

    [Fact]
    public void ListSkuVariants_EmptyGroupId_FailsOnVariantGroupId()
    {
        var validator = new ListSkuVariantsQueryValidator();

        var result = validator.Validate(new ListSkuVariantsQuery(
            Guid.Empty, new PaginationParams(1, 20)));

        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(e => e.PropertyName == "VariantGroupId");
    }

    [Fact]
    public void ListSkus_Valid_Passes()
    {
        var validator = new ListSkusQueryValidator();

        var result = validator.Validate(new ListSkusQuery(
            new PaginationParams(1, 20), null, null));

        result.IsValid.Should().BeTrue();
        result.Errors.Should().BeEmpty();
    }

    [Fact]
    public void ListSkus_PageZero_FailsOnPagingPage()
    {
        var validator = new ListSkusQueryValidator();

        var result = validator.Validate(new ListSkusQuery(
            new PaginationParams(0, 20), null, null));

        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(e => e.PropertyName == "Paging.Page");
    }

    [Fact]
    public void ListCategories_PageSizeOver100_FailsOnPagingPageSize()
    {
        var validator = new ListCategoriesQueryValidator();

        var result = validator.Validate(new ListCategoriesQuery(
            new PaginationParams(1, 500)));

        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(e => e.PropertyName == "Paging.PageSize");
    }

    [Fact]
    public void ListBrands_PageZero_FailsOnPagingPage()
    {
        var validator = new ListBrandsQueryValidator();

        var result = validator.Validate(new ListBrandsQuery(
            new PaginationParams(0, 20)));

        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(e => e.PropertyName == "Paging.Page");
    }

    [Fact]
    public void ListUoms_Valid_Passes()
    {
        var validator = new ListUomsQueryValidator();

        var result = validator.Validate(new ListUomsQuery(new PaginationParams(1, 20)));

        result.IsValid.Should().BeTrue();
        result.Errors.Should().BeEmpty();
    }

    [Fact]
    public void ListTaxSlabs_PageSizeZero_FailsOnPagingPageSize()
    {
        var validator = new ListTaxSlabsQueryValidator();

        var result = validator.Validate(new ListTaxSlabsQuery(
            new PaginationParams(1, 0)));

        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(e => e.PropertyName == "Paging.PageSize");
    }

    [Fact]
    public void ListHsnMasters_Valid_Passes()
    {
        var validator = new ListHsnMastersQueryValidator();

        var result = validator.Validate(new ListHsnMastersQuery(
            new PaginationParams(1, 20)));

        result.IsValid.Should().BeTrue();
        result.Errors.Should().BeEmpty();
    }

    [Fact]
    public void ListVariantGroups_PageZero_FailsOnPagingPage()
    {
        var validator = new ListVariantGroupsQueryValidator();

        var result = validator.Validate(new ListVariantGroupsQuery(
            new PaginationParams(0, 20)));

        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(e => e.PropertyName == "Paging.Page");
    }
}
