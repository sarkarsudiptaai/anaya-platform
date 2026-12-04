using System.Linq.Expressions;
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
using Anaya.Catalog.Application.Repositories;
using Anaya.Catalog.Domain;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentAssertions;
using Xunit;

namespace Anaya.Catalog.Tests;

/// <summary>
/// Handler tests against hand-written in-memory fake repositories. No Moq,
/// no database. The fakes implement the aggregate repository interfaces from
/// Anaya.Catalog.Application, so a handler only ever sees the interface
/// surface it would see in production. Pattern copied from
/// Anaya.Identity.Tests.HandlerTests.
///
/// VERIFIED handler surface (read from Anaya.Catalog.Application on
/// 2026-12-04 — this file was aligned to the landed layer, not to the
/// pre-build assumption):
///   Commands wrap a *Request record (in Anaya.Catalog.Application),
///   one file per command/query holding the command, handler and validator:
///     CreateSkuCommand(CreateSkuRequest) : ICommand&lt;SkuResponse&gt;
///       CreateSkuRequest(SkuCode, Name, CategoryId, BrandId, BaseUomId,
///         MakeOrBuy, HsnCode, Barcode)
///     UpdateSkuCommand(SkuId, UpdateSkuRequest) : ICommand&lt;SkuResponse&gt;
///     DeactivateSkuCommand(SkuId) : ICommand&lt;SkuResponse&gt;
///     AddSkuUomConversionCommand(SkuId, CreateSkuUomConversionRequest)
///         : ICommand&lt;SkuUomConversionResponse&gt;
///     CreateCategoryCommand(CreateCategoryRequest) : ICommand&lt;CategoryResponse&gt;
///     UpdateCategoryCommand(CategoryId, UpdateCategoryRequest)
///         : ICommand&lt;CategoryResponse&gt;
///     DeleteCategoryCommand(CategoryId) : ICommand
///     CreateBrandCommand(CreateBrandRequest) : ICommand&lt;BrandResponse&gt;
///     UpdateBrandCommand(BrandId, UpdateBrandRequest) : ICommand&lt;BrandResponse&gt;
///     DeleteBrandCommand(BrandId) : ICommand
///     CreateUomCommand(CreateUomRequest) : ICommand&lt;UomResponse&gt;
///     UpdateUomCommand(UomId, UpdateUomRequest) : ICommand&lt;UomResponse&gt;
///     DeleteUomCommand(UomId) : ICommand
///     CreateTaxSlabCommand(CreateTaxSlabRequest) : ICommand&lt;TaxSlabResponse&gt;
///     CreateHsnMasterCommand(CreateHsnMasterRequest)
///         : ICommand&lt;HsnMasterResponse&gt;
///     CreateVariantGroupCommand(CreateVariantGroupRequest)
///         : ICommand&lt;VariantGroupResponse&gt;
///     CreateSkuVariantCommand(VariantGroupId, CreateSkuVariantRequest)
///         : ICommand&lt;SkuVariantResponse&gt;
///       CreateSkuVariantRequest(SkuId, AttributeName, AttributeValue)
///   Queries:
///     ListSkusQuery(Paging, CategoryId, Search) : IQuery&lt;PagedResult&lt;SkuResponse&gt;&gt;
///     GetSkuByIdQuery(SkuId) : IQuery&lt;SkuResponse&gt;
///     ListSkuUomConversionsQuery(SkuId, Paging)
///         : IQuery&lt;PagedResult&lt;SkuUomConversionResponse&gt;&gt;
///     ListCategoriesQuery(Paging) / GetCategoryByIdQuery(CategoryId)
///     ListBrandsQuery(Paging) / GetBrandByIdQuery(BrandId)
///     ListUomsQuery(Paging) / GetUomByIdQuery(UomId)
///     ListTaxSlabsQuery(Paging) / GetTaxSlabByIdQuery(TaxSlabId)
///     ListHsnMastersQuery(Paging)
///     ListVariantGroupsQuery(Paging) / ListSkuVariantsQuery(VariantGroupId, Paging)
///   Handler constructors (verified against the landed code):
///     CreateSkuCommandHandler(ISkuRepository, ICategoryRepository,
///         IBrandRepository, IUomRepository, IUnitOfWork,
///         IOutboxWriter, ITenantProvider)
///     UpdateSkuCommandHandler — same dependencies as CreateSku, plus an
///         optional IDistributedCache (cache invalidation on update).
///     DeactivateSkuCommandHandler(ISkuRepository, IUnitOfWork,
///         IOutboxWriter, ITenantProvider, IDistributedCache? = null)
///     AddSkuUomConversionCommandHandler(ISkuRepository, IUomRepository,
///         ISkuUomConversionRepository, IUnitOfWork)
///     CreateCategoryCommandHandler(ICategoryRepository, IUnitOfWork,
///         IOutboxWriter, ITenantProvider)
///     UpdateCategoryCommandHandler(ICategoryRepository, IUnitOfWork)
///     DeleteCategoryCommandHandler(ICategoryRepository, ISkuRepository,
///         IUnitOfWork)
///     CreateUomCommandHandler(IUomRepository, IUnitOfWork, IOutboxWriter,
///         ITenantProvider)
///     UpdateUomCommandHandler(IUomRepository, IUnitOfWork)
///     DeleteUomCommandHandler(IUomRepository, ISkuRepository,
///         ISkuUomConversionRepository, IUnitOfWork)
///     CreateBrandCommandHandler / UpdateBrandCommandHandler
///         (IBrandRepository, IUnitOfWork)
///     DeleteBrandCommandHandler(IBrandRepository, ISkuRepository, IUnitOfWork)
///     CreateTaxSlabCommandHandler(ITaxSlabRepository, IUnitOfWork)
///     CreateHsnMasterCommandHandler(IHsnMasterRepository, IUnitOfWork)
///     CreateVariantGroupCommandHandler(IVariantGroupRepository, IUnitOfWork)
///     CreateSkuVariantCommandHandler(IVariantGroupRepository,
///         ISkuRepository, ISkuVariantRepository, IUnitOfWork)
///     ListSkusQueryHandler(ISkuRepository)
///     GetSkuByIdQueryHandler(ISkuRepository, ITenantProvider,
///         IDistributedCache? cache = null) — the read-through cache stays
///         in this query handler (spec §5); these tests construct it
///         without a cache, relying on the optional parameter.
///     ListSkuUomConversionsQueryHandler(ISkuRepository,
///         ISkuUomConversionRepository)
///     Every other list/get query handler takes its single repository;
///     ListSkuVariantsQueryHandler takes (IVariantGroupRepository,
///         ISkuVariantRepository).
///   Outbox: only Sku / Category / UoM creates (and Sku update/deactivate)
///   write events — Brand / TaxSlab / HSN / Variant creates stay silent
///   (spec §7 decision 2, no new events invented).
///   The Guid.Empty outbox regression (spec §2) is proven at two levels:
///   DomainTests assert every factory assigns a non-empty Id, and
///   CatalogApiTests assert the database outbox row carries the created
///   row's id. These handler tests assert the handler forwards the
///   entity's id into the outbox payload (a handler that wrote the event
///   before Add, or with the wrong id, fails here).
///   NOT testable with in-memory fakes, so deliberately absent here:
///   the duplicate SKU-variant attribute → Conflict. The handler relies
///   on the database unique constraint (DbUpdateException) for that one,
///   and FakeUnitOfWork never throws — it is covered instead by the
///   database-gated CatalogApiTests.CreateSkuVariant_DuplicateAttribute_Returns409.
/// </summary>
public sealed class HandlerTests
{
    // -- Sku commands ----------------------------------------------------

    [Fact]
    public async Task CreateSku_WithValidReferences_SucceedsAndWritesCreatedOutboxRow()
    {
        var world = new World();
        var category = world.SeedCategory();
        var uom = world.SeedUom();
        var brand = world.SeedBrand();

        var result = await world.CreateSkuHandler().Handle(new CreateSkuCommand(
            new CreateSkuRequest(
                SkuCode: "SKU-100",
                Name: "Colgate 100g",
                CategoryId: category.Id,
                BrandId: brand.Id,
                BaseUomId: uom.Id,
                MakeOrBuy: "BUY",
                HsnCode: null,
                Barcode: null)), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.SkuCode.Should().Be("SKU-100");
        result.Value!.Id.Should().NotBe(Guid.Empty);
        result.Value!.IsActive.Should().BeTrue();
        world.Db.Skus.Should().HaveCount(1);
        world.Outbox.Written.Should().ContainSingle(w =>
            w.EventType == "CatalogSkuCreated" && w.AggregateId == result.Value!.Id);
        world.Outbox.Written.Single().Payload.Should().BeOfType<CatalogSkuCreated>();
        ((CatalogSkuCreated)world.Outbox.Written.Single().Payload).SkuCode.Should().Be("SKU-100");
        world.Uow.SaveChangesCalls.Should().Be(1);
    }

    [Fact]
    public async Task CreateSku_WithDuplicateCode_ReturnsConflictAndWritesNothing()
    {
        var world = new World();
        var category = world.SeedCategory();
        var uom = world.SeedUom();
        var handler = world.CreateSkuHandler();

        var first = await handler.Handle(new CreateSkuCommand(
            new CreateSkuRequest("SKU-DUP", "First", category.Id, null,
                uom.Id, "BUY", null, null)),
            CancellationToken.None);
        first.IsSuccess.Should().BeTrue();

        var second = await handler.Handle(new CreateSkuCommand(
            new CreateSkuRequest("SKU-DUP", "Second", category.Id, null,
                uom.Id, "BUY", null, null)),
            CancellationToken.None);

        second.IsFailure.Should().BeTrue();
        second.Error.Should().NotBeNull();
        second.Error!.Code.Should().Be("conflict");
        world.Db.Skus.Should().HaveCount(1);
        world.Outbox.Written.Should().HaveCount(1);
    }

    [Fact]
    public async Task CreateSku_WithUnknownCategory_ReturnsValidation()
    {
        var world = new World();
        var uom = world.SeedUom();

        var result = await world.CreateSkuHandler().Handle(new CreateSkuCommand(
            new CreateSkuRequest("SKU-101", "No category", Guid.NewGuid(), null,
                uom.Id, "BUY", null, null)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error.Should().NotBeNull();
        result.Error!.Code.Should().Be("validation");
        result.Error!.Message.Should().Contain("Category does not exist");
        world.Db.Skus.Should().BeEmpty();
        world.Outbox.Written.Should().BeEmpty();
        world.Uow.SaveChangesCalls.Should().Be(0);
    }

    [Fact]
    public async Task CreateSku_WithUnknownBrand_ReturnsValidation()
    {
        var world = new World();
        var category = world.SeedCategory();
        var uom = world.SeedUom();

        var result = await world.CreateSkuHandler().Handle(new CreateSkuCommand(
            new CreateSkuRequest("SKU-102", "No brand", category.Id, Guid.NewGuid(),
                uom.Id, "BUY", null, null)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        result.Error!.Message.Should().Contain("Brand does not exist");
        world.Db.Skus.Should().BeEmpty();
    }

    [Fact]
    public async Task CreateSku_WithUnknownBaseUom_ReturnsValidation()
    {
        var world = new World();
        var category = world.SeedCategory();

        var result = await world.CreateSkuHandler().Handle(new CreateSkuCommand(
            new CreateSkuRequest("SKU-103", "No UoM", category.Id, null,
                Guid.NewGuid(), "BUY", null, null)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        result.Error!.Message.Should().Contain("Base UoM does not exist");
        world.Db.Skus.Should().BeEmpty();
    }

    [Fact]
    public async Task CreateSku_WithInvalidMakeOrBuy_ReturnsValidationFromDomain()
    {
        var world = new World();
        var category = world.SeedCategory();
        var uom = world.SeedUom();

        var result = await world.CreateSkuHandler().Handle(new CreateSkuCommand(
            new CreateSkuRequest("SKU-104", "Bad make/buy", category.Id, null,
                uom.Id, "RENT", null, null)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        world.Db.Skus.Should().BeEmpty();
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task UpdateSku_WithValidInput_SucceedsAndWritesUpdatedOutboxRow()
    {
        var world = new World();
        var category = world.SeedCategory();
        var uom = world.SeedUom();
        var sku = world.SeedSku(category, uom);

        var result = await world.UpdateSkuHandler().Handle(new UpdateSkuCommand(
            sku.Id,
            new UpdateSkuRequest("Renamed SKU", category.Id, null,
                uom.Id, "MAKE", "4901", "8901234567890")),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Name.Should().Be("Renamed SKU");
        result.Value!.MakeOrBuy.Should().Be("MAKE");
        result.Value!.HsnCode.Should().Be("4901");
        world.Outbox.Written.Should().ContainSingle(w =>
            w.EventType == "CatalogSkuUpdated" && w.AggregateId == sku.Id);
        world.Uow.SaveChangesCalls.Should().Be(1);
    }

    [Fact]
    public async Task UpdateSku_WithUnknownId_ReturnsNotFound()
    {
        var world = new World();
        var category = world.SeedCategory();
        var uom = world.SeedUom();

        var result = await world.UpdateSkuHandler().Handle(new UpdateSkuCommand(
            Guid.NewGuid(),
            new UpdateSkuRequest("Ghost", category.Id, null,
                uom.Id, "BUY", null, null)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task UpdateSku_WithUnknownCategory_ReturnsValidation()
    {
        var world = new World();
        var category = world.SeedCategory();
        var uom = world.SeedUom();
        var sku = world.SeedSku(category, uom);

        var result = await world.UpdateSkuHandler().Handle(new UpdateSkuCommand(
            sku.Id,
            new UpdateSkuRequest("Bad refs", Guid.NewGuid(), null,
                uom.Id, "BUY", null, null)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task DeactivateSku_SetsIsActiveFalseAndWritesUpdatedOutboxRow()
    {
        var world = new World();
        var category = world.SeedCategory();
        var uom = world.SeedUom();
        var sku = world.SeedSku(category, uom);

        var result = await world.DeactivateSkuHandler().Handle(
            new DeactivateSkuCommand(sku.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.IsActive.Should().BeFalse();
        world.Db.Skus.Single().IsActive.Should().BeFalse();
        world.Outbox.Written.Should().ContainSingle(w =>
            w.EventType == "CatalogSkuUpdated" && w.AggregateId == sku.Id);
    }

    [Fact]
    public async Task DeactivateSku_WithUnknownId_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.DeactivateSkuHandler().Handle(
            new DeactivateSkuCommand(Guid.NewGuid()), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task AddSkuUomConversion_WithValidUnits_Succeeds()
    {
        var world = new World();
        var category = world.SeedCategory();
        var pcs = world.SeedUom("PCS");
        var box = world.SeedUom("BOX");
        var sku = world.SeedSku(category, pcs);

        var result = await world.AddSkuUomConversionHandler().Handle(
            new AddSkuUomConversionCommand(sku.Id,
                new CreateSkuUomConversionRequest(box.Id, pcs.Id, 12m)),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.SkuId.Should().Be(sku.Id);
        result.Value!.Factor.Should().Be(12m);
        world.Db.Conversions.Should().HaveCount(1);
        world.Uow.SaveChangesCalls.Should().Be(1);
    }

    [Fact]
    public async Task AddSkuUomConversion_WithUnknownSku_ReturnsNotFound()
    {
        var world = new World();
        var pcs = world.SeedUom("PCS");
        var box = world.SeedUom("BOX");

        var result = await world.AddSkuUomConversionHandler().Handle(
            new AddSkuUomConversionCommand(Guid.NewGuid(),
                new CreateSkuUomConversionRequest(box.Id, pcs.Id, 12m)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
        world.Db.Conversions.Should().BeEmpty();
    }

    [Fact]
    public async Task AddSkuUomConversion_WithUnknownFromUom_ReturnsValidation()
    {
        var world = new World();
        var category = world.SeedCategory();
        var pcs = world.SeedUom("PCS");
        var sku = world.SeedSku(category, pcs);

        var result = await world.AddSkuUomConversionHandler().Handle(
            new AddSkuUomConversionCommand(sku.Id,
                new CreateSkuUomConversionRequest(Guid.NewGuid(), pcs.Id, 12m)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        result.Error!.Message.Should().Contain("From UoM does not exist");
        world.Db.Conversions.Should().BeEmpty();
    }

    [Fact]
    public async Task AddSkuUomConversion_WithSameFromAndTo_ReturnsValidationFromDomain()
    {
        var world = new World();
        var category = world.SeedCategory();
        var pcs = world.SeedUom("PCS");
        var sku = world.SeedSku(category, pcs);

        var result = await world.AddSkuUomConversionHandler().Handle(
            new AddSkuUomConversionCommand(sku.Id,
                new CreateSkuUomConversionRequest(pcs.Id, pcs.Id, 1m)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        world.Db.Conversions.Should().BeEmpty();
    }

    [Fact]
    public async Task AddSkuUomConversion_WithZeroFactor_ReturnsValidationFromDomain()
    {
        var world = new World();
        var category = world.SeedCategory();
        var pcs = world.SeedUom("PCS");
        var box = world.SeedUom("BOX");
        var sku = world.SeedSku(category, pcs);

        var result = await world.AddSkuUomConversionHandler().Handle(
            new AddSkuUomConversionCommand(sku.Id,
                new CreateSkuUomConversionRequest(box.Id, pcs.Id, 0m)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        world.Db.Conversions.Should().BeEmpty();
    }

    // -- Sku queries -----------------------------------------------------

    [Fact]
    public async Task ListSkus_FiltersByCategoryAndSearch()
    {
        var world = new World();
        var food = world.SeedCategory("FOOD");
        var care = world.SeedCategory("CARE");
        var uom = world.SeedUom();
        world.SeedSku(food, uom, code: "SKU-FOOD-1", name: "Toor Dal 1kg");
        world.SeedSku(food, uom, code: "SKU-FOOD-2", name: "Basmati Rice 5kg");
        world.SeedSku(care, uom, code: "SKU-CARE-1", name: "Colgate 100g");

        var byCategory = await world.ListSkusHandler().Handle(
            new ListSkusQuery(new PaginationParams(1, 20), food.Id, null),
            CancellationToken.None);
        byCategory.IsSuccess.Should().BeTrue();
        byCategory.Value!.Total.Should().Be(2);
        byCategory.Value!.Items.Select(i => i.SkuCode).Should().BeEquivalentTo(
            "SKU-FOOD-1", "SKU-FOOD-2");

        var bySearch = await world.ListSkusHandler().Handle(
            new ListSkusQuery(new PaginationParams(1, 20), null, "colgate"),
            CancellationToken.None);
        bySearch.IsSuccess.Should().BeTrue();
        bySearch.Value!.Total.Should().Be(1);
        bySearch.Value!.Items.Single().SkuCode.Should().Be("SKU-CARE-1");

        var all = await world.ListSkusHandler().Handle(
            new ListSkusQuery(new PaginationParams(1, 20), null, null),
            CancellationToken.None);
        all.Value!.Total.Should().Be(3);
    }

    [Fact]
    public async Task GetSkuById_WithKnownId_ReturnsSku()
    {
        var world = new World();
        var category = world.SeedCategory();
        var uom = world.SeedUom();
        var sku = world.SeedSku(category, uom);

        var result = await world.GetSkuByIdHandler().Handle(
            new GetSkuByIdQuery(sku.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Id.Should().Be(sku.Id);
        result.Value!.SkuCode.Should().Be(sku.SkuCode);
    }

    [Fact]
    public async Task GetSkuById_WithUnknownId_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.GetSkuByIdHandler().Handle(
            new GetSkuByIdQuery(Guid.NewGuid()), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task ListSkuUomConversions_WithUnknownSku_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.ListSkuUomConversionsHandler().Handle(
            new ListSkuUomConversionsQuery(Guid.NewGuid(), new PaginationParams(1, 20)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task ListSkuUomConversions_AfterAddingOne_ReturnsIt()
    {
        var world = new World();
        var category = world.SeedCategory();
        var pcs = world.SeedUom("PCS");
        var box = world.SeedUom("BOX");
        var sku = world.SeedSku(category, pcs);
        await world.AddSkuUomConversionHandler().Handle(
            new AddSkuUomConversionCommand(sku.Id,
                new CreateSkuUomConversionRequest(box.Id, pcs.Id, 12m)),
            CancellationToken.None);

        var result = await world.ListSkuUomConversionsHandler().Handle(
            new ListSkuUomConversionsQuery(sku.Id, new PaginationParams(1, 20)),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Total.Should().Be(1);
        result.Value!.Items.Single().Factor.Should().Be(12m);
    }

    // -- Category commands ----------------------------------------------

    [Fact]
    public async Task CreateCategory_WithValidInput_SucceedsAndWritesCreatedOutboxRow()
    {
        var world = new World();

        var result = await world.CreateCategoryHandler().Handle(
            new CreateCategoryCommand(
                new CreateCategoryRequest("PERSONAL-CARE", "Personal Care", null)),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Code.Should().Be("PERSONAL-CARE");
        result.Value!.Id.Should().NotBe(Guid.Empty);
        world.Db.Categories.Should().HaveCount(1);
        world.Outbox.Written.Should().ContainSingle(w =>
            w.EventType == "CatalogCategoryCreated" && w.AggregateId == result.Value!.Id);
        world.Outbox.Written.Single().Payload.Should().BeOfType<CatalogCategoryCreated>();
        world.Uow.SaveChangesCalls.Should().Be(1);
    }

    [Fact]
    public async Task CreateCategory_WithDuplicateCode_ReturnsConflict()
    {
        var world = new World();
        var handler = world.CreateCategoryHandler();
        var first = await handler.Handle(
            new CreateCategoryCommand(new CreateCategoryRequest("DUP", "First", null)),
            CancellationToken.None);
        first.IsSuccess.Should().BeTrue();

        var second = await handler.Handle(
            new CreateCategoryCommand(new CreateCategoryRequest("DUP", "Second", null)),
            CancellationToken.None);

        second.IsFailure.Should().BeTrue();
        second.Error!.Code.Should().Be("conflict");
        world.Db.Categories.Should().HaveCount(1);
        world.Outbox.Written.Should().HaveCount(1);
    }

    [Fact]
    public async Task CreateCategory_WithUnknownParent_ReturnsValidation()
    {
        var world = new World();

        var result = await world.CreateCategoryHandler().Handle(
            new CreateCategoryCommand(
                new CreateCategoryRequest("CHILD", "Orphan", Guid.NewGuid())),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        result.Error!.Message.Should().Contain("Parent category does not exist");
        world.Db.Categories.Should().BeEmpty();
    }

    [Fact]
    public async Task CreateCategory_WithKnownParent_LinksToParent()
    {
        var world = new World();
        var parent = world.SeedCategory("PARENT");

        var result = await world.CreateCategoryHandler().Handle(
            new CreateCategoryCommand(
                new CreateCategoryRequest("CHILD", "Child", parent.Id)),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.ParentId.Should().Be(parent.Id);
    }

    [Fact]
    public async Task UpdateCategory_WithValidInput_Succeeds()
    {
        var world = new World();
        var category = world.SeedCategory("OLD");

        var result = await world.UpdateCategoryHandler().Handle(
            new UpdateCategoryCommand(category.Id,
                new UpdateCategoryRequest("Renamed", null)),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Name.Should().Be("Renamed");
        result.Value!.Code.Should().Be("OLD");
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task UpdateCategory_WithUnknownId_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.UpdateCategoryHandler().Handle(
            new UpdateCategoryCommand(Guid.NewGuid(),
                new UpdateCategoryRequest("Ghost", null)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task UpdateCategory_AsItsOwnParent_ReturnsValidation()
    {
        var world = new World();
        var category = world.SeedCategory();

        var result = await world.UpdateCategoryHandler().Handle(
            new UpdateCategoryCommand(category.Id,
                new UpdateCategoryRequest("Self parent", category.Id)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        result.Error!.Message.Should().Contain("cannot be its own parent");
    }

    [Fact]
    public async Task DeleteCategory_WhenUnused_Succeeds()
    {
        var world = new World();
        var category = world.SeedCategory();

        var result = await world.DeleteCategoryHandler().Handle(
            new DeleteCategoryCommand(category.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        world.Db.Categories.Should().BeEmpty();
        world.Uow.SaveChangesCalls.Should().Be(1);
    }

    [Fact]
    public async Task DeleteCategory_WithUnknownId_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.DeleteCategoryHandler().Handle(
            new DeleteCategoryCommand(Guid.NewGuid()), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task DeleteCategory_WithChildCategories_ReturnsConflict()
    {
        var world = new World();
        var parent = world.SeedCategory("PARENT");
        world.SeedCategory("CHILD", parent.Id);

        var result = await world.DeleteCategoryHandler().Handle(
            new DeleteCategoryCommand(parent.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("conflict");
        result.Error!.Message.Should().Contain("child categories");
        world.Db.Categories.Should().HaveCount(2);
    }

    [Fact]
    public async Task DeleteCategory_UsedBySku_ReturnsConflict()
    {
        var world = new World();
        var category = world.SeedCategory();
        var uom = world.SeedUom();
        world.SeedSku(category, uom);

        var result = await world.DeleteCategoryHandler().Handle(
            new DeleteCategoryCommand(category.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("conflict");
        result.Error!.Message.Should().Contain("used by one or more SKUs");
        world.Db.Categories.Should().HaveCount(1);
    }

    // -- Category queries ------------------------------------------------

    [Fact]
    public async Task ListCategories_ReturnsPaged()
    {
        var world = new World();
        world.SeedCategory("A");
        world.SeedCategory("B");

        var result = await world.ListCategoriesHandler().Handle(
            new ListCategoriesQuery(new PaginationParams(1, 20)), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Total.Should().Be(2);
    }

    [Fact]
    public async Task GetCategoryById_WithUnknownId_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.GetCategoryByIdHandler().Handle(
            new GetCategoryByIdQuery(Guid.NewGuid()), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    // -- UoM commands ----------------------------------------------------

    [Fact]
    public async Task CreateUom_WithValidInput_SucceedsAndWritesCreatedOutboxRow()
    {
        var world = new World();

        var result = await world.CreateUomHandler().Handle(
            new CreateUomCommand(new CreateUomRequest("PCS", "Each", true, null, null)),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Code.Should().Be("PCS");
        result.Value!.Id.Should().NotBe(Guid.Empty);
        world.Outbox.Written.Should().ContainSingle(w =>
            w.EventType == "CatalogUomCreated" && w.AggregateId == result.Value!.Id);
        world.Outbox.Written.Single().Payload.Should().BeOfType<CatalogUomCreated>();
    }

    [Fact]
    public async Task CreateUom_WithDuplicateCode_ReturnsConflict()
    {
        var world = new World();
        var handler = world.CreateUomHandler();
        var first = await handler.Handle(
            new CreateUomCommand(new CreateUomRequest("PCS", "Each", true, null, null)),
            CancellationToken.None);
        first.IsSuccess.Should().BeTrue();

        var second = await handler.Handle(
            new CreateUomCommand(new CreateUomRequest("PCS", "Pieces", true, null, null)),
            CancellationToken.None);

        second.IsFailure.Should().BeTrue();
        second.Error!.Code.Should().Be("conflict");
        world.Db.Uoms.Should().HaveCount(1);
    }

    [Fact]
    public async Task CreateUom_WithUnknownBaseUom_ReturnsValidation()
    {
        var world = new World();

        var result = await world.CreateUomHandler().Handle(
            new CreateUomCommand(
                new CreateUomRequest("BOX", "Box", false, Guid.NewGuid(), 12m)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        result.Error!.Message.Should().Contain("Base UoM does not exist");
        world.Db.Uoms.Should().BeEmpty();
    }

    [Fact]
    public async Task UpdateUom_WithValidInput_Succeeds()
    {
        var world = new World();
        var uom = world.SeedUom();

        var result = await world.UpdateUomHandler().Handle(
            new UpdateUomCommand(uom.Id,
                new UpdateUomRequest("Piece", true, null, null)),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Name.Should().Be("Piece");
    }

    [Fact]
    public async Task UpdateUom_AsItsOwnBase_ReturnsValidation()
    {
        var world = new World();
        var uom = world.SeedUom();

        var result = await world.UpdateUomHandler().Handle(
            new UpdateUomCommand(uom.Id,
                new UpdateUomRequest("Self base", false, uom.Id, 1m)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        result.Error!.Message.Should().Contain("cannot be its own base UoM");
    }

    [Fact]
    public async Task DeleteUom_WhenUnused_Succeeds()
    {
        var world = new World();
        var uom = world.SeedUom();

        var result = await world.DeleteUomHandler().Handle(
            new DeleteUomCommand(uom.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        world.Db.Uoms.Should().BeEmpty();
    }

    [Fact]
    public async Task DeleteUom_UsedAsSkuBaseUnit_ReturnsConflict()
    {
        var world = new World();
        var category = world.SeedCategory();
        var uom = world.SeedUom();
        world.SeedSku(category, uom);

        var result = await world.DeleteUomHandler().Handle(
            new DeleteUomCommand(uom.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("conflict");
        result.Error!.Message.Should().Contain("base unit of one or more SKUs");
        world.Db.Uoms.Should().HaveCount(1);
    }

    [Fact]
    public async Task DeleteUom_UsedInConversion_ReturnsConflict()
    {
        var world = new World();
        var category = world.SeedCategory();
        var pcs = world.SeedUom("PCS");
        var box = world.SeedUom("BOX");
        var sku = world.SeedSku(category, pcs);
        await world.AddSkuUomConversionHandler().Handle(
            new AddSkuUomConversionCommand(sku.Id,
                new CreateSkuUomConversionRequest(box.Id, pcs.Id, 12m)),
            CancellationToken.None);

        var result = await world.DeleteUomHandler().Handle(
            new DeleteUomCommand(box.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("conflict");
        result.Error!.Message.Should().Contain("used in one or more SKU conversions");
    }

    // -- UoM queries -----------------------------------------------------

    [Fact]
    public async Task ListUoms_ReturnsPaged()
    {
        var world = new World();
        world.SeedUom("PCS");
        world.SeedUom("BOX");

        var result = await world.ListUomsHandler().Handle(
            new ListUomsQuery(new PaginationParams(1, 20)), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Total.Should().Be(2);
    }

    [Fact]
    public async Task GetUomById_WithUnknownId_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.GetUomByIdHandler().Handle(
            new GetUomByIdQuery(Guid.NewGuid()), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    // -- Brand commands --------------------------------------------------

    [Fact]
    public async Task CreateBrand_WithValidInput_SucceedsAndWritesNoOutboxEvent()
    {
        var world = new World();

        var result = await world.CreateBrandHandler().Handle(
            new CreateBrandCommand(new CreateBrandRequest("Amul")),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Name.Should().Be("Amul");
        result.Value!.Id.Should().NotBe(Guid.Empty);
        // Brand creates stay silent: no event exists for them (spec §7.2).
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task CreateBrand_WithDuplicateName_ReturnsConflict()
    {
        var world = new World();
        var handler = world.CreateBrandHandler();
        var first = await handler.Handle(
            new CreateBrandCommand(new CreateBrandRequest("Amul")),
            CancellationToken.None);
        first.IsSuccess.Should().BeTrue();

        var second = await handler.Handle(
            new CreateBrandCommand(new CreateBrandRequest("Amul")),
            CancellationToken.None);

        second.IsFailure.Should().BeTrue();
        second.Error!.Code.Should().Be("conflict");
        world.Db.Brands.Should().HaveCount(1);
    }

    [Fact]
    public async Task UpdateBrand_WithValidInput_Succeeds()
    {
        var world = new World();
        var brand = world.SeedBrand("Old Name");

        var result = await world.UpdateBrandHandler().Handle(
            new UpdateBrandCommand(brand.Id, new UpdateBrandRequest("New Name")),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Name.Should().Be("New Name");
    }

    [Fact]
    public async Task UpdateBrand_WithUnknownId_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.UpdateBrandHandler().Handle(
            new UpdateBrandCommand(Guid.NewGuid(), new UpdateBrandRequest("Ghost")),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task DeleteBrand_WhenUnused_Succeeds()
    {
        var world = new World();
        var brand = world.SeedBrand();

        var result = await world.DeleteBrandHandler().Handle(
            new DeleteBrandCommand(brand.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        world.Db.Brands.Should().BeEmpty();
    }

    [Fact]
    public async Task DeleteBrand_UsedBySku_ReturnsConflict()
    {
        var world = new World();
        var category = world.SeedCategory();
        var uom = world.SeedUom();
        var brand = world.SeedBrand();
        world.SeedSku(category, uom, brand);

        var result = await world.DeleteBrandHandler().Handle(
            new DeleteBrandCommand(brand.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("conflict");
        result.Error!.Message.Should().Contain("used by one or more SKUs");
        world.Db.Brands.Should().HaveCount(1);
    }

    // -- Brand queries ---------------------------------------------------

    [Fact]
    public async Task ListBrands_ReturnsPaged()
    {
        var world = new World();
        world.SeedBrand("Amul");
        world.SeedBrand("Colgate");

        var result = await world.ListBrandsHandler().Handle(
            new ListBrandsQuery(new PaginationParams(1, 20)), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Total.Should().Be(2);
    }

    [Fact]
    public async Task GetBrandById_WithUnknownId_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.GetBrandByIdHandler().Handle(
            new GetBrandByIdQuery(Guid.NewGuid()), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    // -- Tax slab commands -----------------------------------------------

    [Fact]
    public async Task CreateTaxSlab_WithValidInput_SucceedsAndWritesNoOutboxEvent()
    {
        var world = new World();

        var result = await world.CreateTaxSlabHandler().Handle(
            new CreateTaxSlabCommand(
                new CreateTaxSlabRequest("GST-18", 9m, 9m, 18m,
                    new DateOnly(2024, 1, 1), null)),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Code.Should().Be("GST-18");
        result.Value!.IgstRate.Should().Be(18m);
        // Tax slab creates stay silent: no event exists for them (spec §7.2).
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task CreateTaxSlab_WithDuplicateCodeAndDate_ReturnsConflict()
    {
        var world = new World();
        var handler = world.CreateTaxSlabHandler();
        var from = new DateOnly(2024, 1, 1);
        var first = await handler.Handle(
            new CreateTaxSlabCommand(
                new CreateTaxSlabRequest("GST-18", 9m, 9m, 18m, from, null)),
            CancellationToken.None);
        first.IsSuccess.Should().BeTrue();

        var second = await handler.Handle(
            new CreateTaxSlabCommand(
                new CreateTaxSlabRequest("GST-18", 9m, 9m, 18m, from, null)),
            CancellationToken.None);

        second.IsFailure.Should().BeTrue();
        second.Error!.Code.Should().Be("conflict");
        world.Db.TaxSlabs.Should().HaveCount(1);
    }

    [Fact]
    public async Task CreateTaxSlab_WithNegativeRate_ReturnsValidationFromDomain()
    {
        var world = new World();

        var result = await world.CreateTaxSlabHandler().Handle(
            new CreateTaxSlabCommand(
                new CreateTaxSlabRequest("GST-NEG", -1m, 9m, 18m, null, null)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        world.Db.TaxSlabs.Should().BeEmpty();
    }

    // -- Tax slab queries ------------------------------------------------

    [Fact]
    public async Task ListTaxSlabs_ReturnsPaged()
    {
        var world = new World();
        world.SeedTaxSlab("GST-5");
        world.SeedTaxSlab("GST-18");

        var result = await world.ListTaxSlabsHandler().Handle(
            new ListTaxSlabsQuery(new PaginationParams(1, 20)), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Total.Should().Be(2);
    }

    [Fact]
    public async Task GetTaxSlabById_WithUnknownId_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.GetTaxSlabByIdHandler().Handle(
            new GetTaxSlabByIdQuery(Guid.NewGuid()), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    // -- HSN commands ----------------------------------------------------

    [Fact]
    public async Task CreateHsnMaster_WithValidInput_SucceedsAndWritesNoOutboxEvent()
    {
        var world = new World();

        var result = await world.CreateHsnMasterHandler().Handle(
            new CreateHsnMasterCommand(
                new CreateHsnMasterRequest("4901", "Printed books", 5m)),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.HsnCode.Should().Be("4901");
        result.Value!.GstRate.Should().Be(5m);
        // HSN creates stay silent: no event exists for them (spec §7.2).
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task CreateHsnMaster_WithDuplicateCode_ReturnsConflict()
    {
        var world = new World();
        var handler = world.CreateHsnMasterHandler();
        var first = await handler.Handle(
            new CreateHsnMasterCommand(
                new CreateHsnMasterRequest("4901", "Printed books", 5m)),
            CancellationToken.None);
        first.IsSuccess.Should().BeTrue();

        var second = await handler.Handle(
            new CreateHsnMasterCommand(
                new CreateHsnMasterRequest("4901", "Books again", 12m)),
            CancellationToken.None);

        second.IsFailure.Should().BeTrue();
        second.Error!.Code.Should().Be("conflict");
        world.Db.HsnMasters.Should().HaveCount(1);
    }

    // -- HSN queries -----------------------------------------------------

    [Fact]
    public async Task ListHsnMasters_ReturnsPaged()
    {
        var world = new World();
        world.SeedHsnMaster("4901");
        world.SeedHsnMaster("3306");

        var result = await world.ListHsnMastersHandler().Handle(
            new ListHsnMastersQuery(new PaginationParams(1, 20)), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Total.Should().Be(2);
    }

    // -- Variant commands ------------------------------------------------

    [Fact]
    public async Task CreateVariantGroup_WithValidInput_SucceedsAndWritesNoOutboxEvent()
    {
        var world = new World();

        var result = await world.CreateVariantGroupHandler().Handle(
            new CreateVariantGroupCommand(
                new CreateVariantGroupRequest("Size", "Pack sizes")),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Name.Should().Be("Size");
        result.Value!.Id.Should().NotBe(Guid.Empty);
        // Variant creates stay silent: no event exists for them (spec §7.2).
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task CreateSkuVariant_WithValidInput_Succeeds()
    {
        var world = new World();
        var group = world.SeedVariantGroup();
        var category = world.SeedCategory();
        var uom = world.SeedUom();
        var sku = world.SeedSku(category, uom);

        var result = await world.CreateSkuVariantHandler().Handle(
            new CreateSkuVariantCommand(group.Id,
                new CreateSkuVariantRequest(sku.Id, "Size", "100g")),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.VariantGroupId.Should().Be(group.Id);
        result.Value!.SkuId.Should().Be(sku.Id);
        result.Value!.AttributeName.Should().Be("Size");
        result.Value!.AttributeValue.Should().Be("100g");
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task CreateSkuVariant_WithUnknownGroup_ReturnsNotFound()
    {
        var world = new World();
        var category = world.SeedCategory();
        var uom = world.SeedUom();
        var sku = world.SeedSku(category, uom);

        var result = await world.CreateSkuVariantHandler().Handle(
            new CreateSkuVariantCommand(Guid.NewGuid(),
                new CreateSkuVariantRequest(sku.Id, "Size", "100g")),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
        world.Db.Variants.Should().BeEmpty();
    }

    [Fact]
    public async Task CreateSkuVariant_WithUnknownSku_ReturnsValidation()
    {
        var world = new World();
        var group = world.SeedVariantGroup();

        var result = await world.CreateSkuVariantHandler().Handle(
            new CreateSkuVariantCommand(group.Id,
                new CreateSkuVariantRequest(Guid.NewGuid(), "Size", "100g")),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        result.Error!.Message.Should().Contain("SKU does not exist");
        world.Db.Variants.Should().BeEmpty();
    }

    // -- Variant queries -------------------------------------------------

    [Fact]
    public async Task ListVariantGroups_ReturnsPaged()
    {
        var world = new World();
        world.SeedVariantGroup("Size");
        world.SeedVariantGroup("Flavour");

        var result = await world.ListVariantGroupsHandler().Handle(
            new ListVariantGroupsQuery(new PaginationParams(1, 20)), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Total.Should().Be(2);
    }

    [Fact]
    public async Task ListSkuVariants_WithUnknownGroup_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.ListSkuVariantsHandler().Handle(
            new ListSkuVariantsQuery(Guid.NewGuid(), new PaginationParams(1, 20)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task ListSkuVariants_AfterAddingOne_ReturnsIt()
    {
        var world = new World();
        var group = world.SeedVariantGroup();
        var category = world.SeedCategory();
        var uom = world.SeedUom();
        var sku = world.SeedSku(category, uom);
        await world.CreateSkuVariantHandler().Handle(
            new CreateSkuVariantCommand(group.Id,
                new CreateSkuVariantRequest(sku.Id, "Size", "100g")),
            CancellationToken.None);

        var result = await world.ListSkuVariantsHandler().Handle(
            new ListSkuVariantsQuery(group.Id, new PaginationParams(1, 20)),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Total.Should().Be(1);
        result.Value!.Items.Single().AttributeValue.Should().Be("100g");
    }

    // -- world builders --------------------------------------------------

    /// <summary>
    /// One in-memory world per test: the fake database, the repositories
    /// over it, the recording outbox and the counting unit of work, plus
    /// the handler factories and the seed helpers. Handlers are built
    /// fresh per call so every test sees the same dependency order as the
    /// header documents. The repositories are the aggregate interfaces
    /// (ISkuRepository, ICategoryRepository, ...) — the fakes below
    /// implement those interfaces over the shared in-memory store.
    /// </summary>
    private sealed class World
    {
        public FakeDatabase Db { get; } = new();
        public Guid TenantId { get; } = Guid.NewGuid();
        public RecordingOutboxWriter Outbox { get; } = new();
        public FakeUnitOfWork Uow { get; } = new();

        public FakeCategoryRepository Categories { get; }
        public FakeBrandRepository Brands { get; }
        public FakeUomRepository Uoms { get; }
        public FakeSkuRepository Skus { get; }
        public FakeSkuUomConversionRepository Conversions { get; }
        public FakeVariantGroupRepository VariantGroups { get; }
        public FakeSkuVariantRepository Variants { get; }
        public FakeTaxSlabRepository TaxSlabs { get; }
        public FakeHsnMasterRepository HsnMasters { get; }

        public World()
        {
            Categories = new FakeCategoryRepository(Db.Categories);
            Brands = new FakeBrandRepository(Db.Brands);
            Uoms = new FakeUomRepository(Db.Uoms);
            Skus = new FakeSkuRepository(Db.Skus);
            Conversions = new FakeSkuUomConversionRepository(Db.Conversions);
            VariantGroups = new FakeVariantGroupRepository(Db.VariantGroups);
            Variants = new FakeSkuVariantRepository(Db.Variants);
            TaxSlabs = new FakeTaxSlabRepository(Db.TaxSlabs);
            HsnMasters = new FakeHsnMasterRepository(Db.HsnMasters);
        }

        public ITenantProvider Tenant => new FixedTenantProvider(TenantId);

        public CreateSkuCommandHandler CreateSkuHandler() =>
            new(Skus, Categories, Brands, Uoms, Uow, Outbox, Tenant);

        public UpdateSkuCommandHandler UpdateSkuHandler() =>
            new(Skus, Categories, Brands, Uoms, Uow, Outbox, Tenant);

        public DeactivateSkuCommandHandler DeactivateSkuHandler() =>
            new(Skus, Uow, Outbox, Tenant);

        public AddSkuUomConversionCommandHandler AddSkuUomConversionHandler() =>
            new(Skus, Uoms, Conversions, Uow);

        public ListSkusQueryHandler ListSkusHandler() => new(Skus);

        public GetSkuByIdQueryHandler GetSkuByIdHandler() => new(Skus, Tenant);

        public ListSkuUomConversionsQueryHandler ListSkuUomConversionsHandler() =>
            new(Skus, Conversions);

        public CreateCategoryCommandHandler CreateCategoryHandler() =>
            new(Categories, Uow, Outbox, Tenant);

        public UpdateCategoryCommandHandler UpdateCategoryHandler() =>
            new(Categories, Uow);

        public DeleteCategoryCommandHandler DeleteCategoryHandler() =>
            new(Categories, Skus, Uow);

        public ListCategoriesQueryHandler ListCategoriesHandler() => new(Categories);

        public GetCategoryByIdQueryHandler GetCategoryByIdHandler() => new(Categories);

        public CreateUomCommandHandler CreateUomHandler() =>
            new(Uoms, Uow, Outbox, Tenant);

        public UpdateUomCommandHandler UpdateUomHandler() => new(Uoms, Uow);

        public DeleteUomCommandHandler DeleteUomHandler() =>
            new(Uoms, Skus, Conversions, Uow);

        public ListUomsQueryHandler ListUomsHandler() => new(Uoms);

        public GetUomByIdQueryHandler GetUomByIdHandler() => new(Uoms);

        public CreateBrandCommandHandler CreateBrandHandler() => new(Brands, Uow);

        public UpdateBrandCommandHandler UpdateBrandHandler() => new(Brands, Uow);

        public DeleteBrandCommandHandler DeleteBrandHandler() =>
            new(Brands, Skus, Uow);

        public ListBrandsQueryHandler ListBrandsHandler() => new(Brands);

        public GetBrandByIdQueryHandler GetBrandByIdHandler() => new(Brands);

        public CreateTaxSlabCommandHandler CreateTaxSlabHandler() => new(TaxSlabs, Uow);

        public ListTaxSlabsQueryHandler ListTaxSlabsHandler() => new(TaxSlabs);

        public GetTaxSlabByIdQueryHandler GetTaxSlabByIdHandler() => new(TaxSlabs);

        public CreateHsnMasterCommandHandler CreateHsnMasterHandler() =>
            new(HsnMasters, Uow);

        public ListHsnMastersQueryHandler ListHsnMastersHandler() => new(HsnMasters);

        public CreateVariantGroupCommandHandler CreateVariantGroupHandler() =>
            new(VariantGroups, Uow);

        public CreateSkuVariantCommandHandler CreateSkuVariantHandler() =>
            new(VariantGroups, Skus, Variants, Uow);

        public ListVariantGroupsQueryHandler ListVariantGroupsHandler() =>
            new(VariantGroups);

        public ListSkuVariantsQueryHandler ListSkuVariantsHandler() =>
            new(VariantGroups, Variants);

        public Category SeedCategory(string code = "CAT-1", Guid? parentId = null)
        {
            var category = Category.Create(code, $"Category {code}", parentId).Value!;
            Categories.Add(category);
            return category;
        }

        public Uom SeedUom(string code = "PCS")
        {
            var uom = Uom.Create(code, $"Unit {code}", true, null, null).Value!;
            Uoms.Add(uom);
            return uom;
        }

        public Brand SeedBrand(string name = "Test Brand")
        {
            var brand = Brand.Create(name).Value!;
            Brands.Add(brand);
            return brand;
        }

        public Sku SeedSku(Category category, Uom uom, Brand? brand = null,
            string code = "SKU-1", string name = "Test SKU")
        {
            var sku = Sku.Create(code, name, category.Id, brand?.Id, uom.Id,
                "BUY", null, null).Value!;
            Skus.Add(sku);
            return sku;
        }

        public TaxSlab SeedTaxSlab(string code)
        {
            var slab = TaxSlab.Create(code, 2.5m, 2.5m, 5m, null, null).Value!;
            TaxSlabs.Add(slab);
            return slab;
        }

        public HsnMaster SeedHsnMaster(string hsnCode)
        {
            var hsn = HsnMaster.Create(hsnCode, $"HSN {hsnCode}", 5m).Value!;
            HsnMasters.Add(hsn);
            return hsn;
        }

        public VariantGroup SeedVariantGroup(string name = "Size")
        {
            var group = VariantGroup.Create(name, null).Value!;
            VariantGroups.Add(group);
            return group;
        }
    }
}

/// <summary>
/// The shared in-memory store behind the fake repositories: one list per
/// aggregate, so cross-aggregate lookups (SKU → category / brand / UoM)
/// see the same rows the test seeded, exactly like one DbContext would.
/// </summary>
internal sealed class FakeDatabase
{
    public List<Category> Categories { get; } = new();
    public List<Brand> Brands { get; } = new();
    public List<Uom> Uoms { get; } = new();
    public List<Sku> Skus { get; } = new();
    public List<SkuUomConversion> Conversions { get; } = new();
    public List<VariantGroup> VariantGroups { get; } = new();
    public List<SkuVariant> Variants { get; } = new();
    public List<TaxSlab> TaxSlabs { get; } = new();
    public List<HsnMaster> HsnMasters { get; } = new();
}

/// <summary>
/// Generic in-memory stand-in for <see cref="IRepository{T}"/>.
/// Mirrors the EF behaviour the handlers rely on: Add assigns a Guid id when
/// the entity has none yet (EF Core generates Guid keys on Add), ListAsync
/// filters, orders deterministically (CreatedAt, then Id) and pages.
/// TenantId is NOT stamped here — the DbContext owns stamping in production;
/// tests that need a TenantId set it on the entity before Add (the domain
/// factories do not take a tenant id; the outbox tenant comes from the
/// ITenantProvider the handler was built with).
/// </summary>
internal class InMemoryRepository<T> : IRepository<T> where T : class
{
    private readonly List<T> _store;

    public InMemoryRepository() : this(new List<T>())
    {
    }

    public InMemoryRepository(List<T> store)
    {
        _store = store;
    }

    public IReadOnlyList<T> Items => _store;

    public Task<T?> GetByIdAsync(Guid id, CancellationToken ct = default)
    {
        var found = _store.FirstOrDefault(e => ReadId(e) == id);
        return Task.FromResult(found);
    }

    public Task<bool> ExistsAsync(
        Expression<Func<T, bool>> predicate, CancellationToken ct = default)
    {
        return Task.FromResult(_store.Any(predicate.Compile()));
    }

    public Task<PagedResult<T>> ListAsync(
        Expression<Func<T, bool>>? predicate, PaginationParams paging,
        CancellationToken ct = default)
    {
        IEnumerable<T> query = _store;
        if (predicate is not null)
        {
            var compiled = predicate.Compile();
            query = query.Where(compiled);
        }

        var ordered = query
            .OrderBy(ReadCreatedAt)
            .ThenBy(ReadId)
            .ToList();
        var page = paging.NormalizedPage;
        var pageSize = paging.NormalizedPageSize;
        var items = ordered.Skip((page - 1) * pageSize).Take(pageSize).ToList();
        return Task.FromResult(new PagedResult<T>(items, page, pageSize, ordered.Count));
    }

    public void Add(T entity)
    {
        if (ReadId(entity) == Guid.Empty)
        {
            WriteId(entity, Guid.NewGuid());
        }

        _store.Add(entity);
    }

    public void Remove(T entity)
    {
        _store.Remove(entity);
    }

    private static Guid ReadId(T entity)
    {
        var prop = typeof(T).GetProperty("Id")
            ?? throw new InvalidOperationException($"{typeof(T).Name} has no Id property.");
        return (Guid)prop.GetValue(entity)!;
    }

    private static void WriteId(T entity, Guid id)
    {
        var prop = typeof(T).GetProperty("Id")
            ?? throw new InvalidOperationException($"{typeof(T).Name}.Id has no setter.");
        var setter = prop.GetSetMethod(nonPublic: true)
            ?? throw new InvalidOperationException($"{typeof(T).Name}.Id has no setter.");
        setter.Invoke(entity, new object[] { id });
    }

    private static DateTimeOffset ReadCreatedAt(T entity)
    {
        var prop = typeof(T).GetProperty("CreatedAt");
        return prop is null ? DateTimeOffset.MinValue : (DateTimeOffset)prop.GetValue(entity)!;
    }
}

/// <summary>
/// One fake per aggregate interface: the aggregate interfaces are empty
/// extensions of IRepository&lt;T&gt;, so each fake is just the generic
/// in-memory repository typed to that aggregate's interface. The handler
/// constructors take the aggregate interfaces, not IRepository&lt;T&gt;.
/// </summary>
internal sealed class FakeSkuRepository : InMemoryRepository<Sku>, ISkuRepository
{
    public FakeSkuRepository(List<Sku> store) : base(store)
    {
    }
}

internal sealed class FakeCategoryRepository : InMemoryRepository<Category>, ICategoryRepository
{
    public FakeCategoryRepository(List<Category> store) : base(store)
    {
    }
}

internal sealed class FakeBrandRepository : InMemoryRepository<Brand>, IBrandRepository
{
    public FakeBrandRepository(List<Brand> store) : base(store)
    {
    }
}

internal sealed class FakeUomRepository : InMemoryRepository<Uom>, IUomRepository
{
    public FakeUomRepository(List<Uom> store) : base(store)
    {
    }
}

internal sealed class FakeSkuUomConversionRepository
    : InMemoryRepository<SkuUomConversion>, ISkuUomConversionRepository
{
    public FakeSkuUomConversionRepository(List<SkuUomConversion> store) : base(store)
    {
    }
}

internal sealed class FakeVariantGroupRepository
    : InMemoryRepository<VariantGroup>, IVariantGroupRepository
{
    public FakeVariantGroupRepository(List<VariantGroup> store) : base(store)
    {
    }
}

internal sealed class FakeSkuVariantRepository : InMemoryRepository<SkuVariant>, ISkuVariantRepository
{
    public FakeSkuVariantRepository(List<SkuVariant> store) : base(store)
    {
    }
}

internal sealed class FakeTaxSlabRepository : InMemoryRepository<TaxSlab>, ITaxSlabRepository
{
    public FakeTaxSlabRepository(List<TaxSlab> store) : base(store)
    {
    }
}

internal sealed class FakeHsnMasterRepository : InMemoryRepository<HsnMaster>, IHsnMasterRepository
{
    public FakeHsnMasterRepository(List<HsnMaster> store) : base(store)
    {
    }
}

internal sealed class FakeUnitOfWork : IUnitOfWork
{
    public int SaveChangesCalls { get; private set; }

    public Task<int> SaveChangesAsync(CancellationToken ct = default)
    {
        SaveChangesCalls++;
        return Task.FromResult(1);
    }
}

internal sealed class RecordingOutboxWriter : IOutboxWriter
{
    public List<(string AggregateType, Guid AggregateId, string EventType, object Payload)> Written { get; } = new();

    public Task AddAsync(
        string aggregateType, Guid aggregateId, string eventType, object payload,
        CancellationToken ct = default)
    {
        Written.Add((aggregateType, aggregateId, eventType, payload));
        return Task.CompletedTask;
    }
}
