using Anaya.Pricing.Application;
using Anaya.Pricing.Domain;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentAssertions;
using Xunit;

namespace Anaya.Pricing.Tests;

/// <summary>
/// Handler tests, calling MediatR handlers directly (Handle(cmd, ct)) with
/// in-memory fakes — no PostgreSQL, no HTTP. Validation is NOT tested here
/// through the handlers: it runs in the MediatR ValidationBehavior pipeline
/// before a handler is called, so validator rules are tested against the
/// FluentValidation validators directly. Authorization is NOT tested here
/// either: it lives at the controller (Shared.Security "perm" claims).
/// </summary>
public sealed class HandlerTests
{
    private static readonly Guid TenantId = Guid.Parse("00000000-0000-0000-0000-000000000001");
    private static readonly Guid UserId = Guid.Parse("00000000-0000-0000-0000-000000000002");
    private static readonly DateOnly Today = new(2026, 11, 21);

    [Fact]
    public async Task DuplicatePriceListCode_ReturnsConflict()
    {
        var lists = new FakePriceListRepository();
        var uow = new FakeUnitOfWork();
        var handler = new CreatePriceListHandler(lists, uow);
        var code = $"CENTRAL-{Guid.NewGuid():N}";
        (await handler.Handle(new CreatePriceListCommand(code, "Central", "CENTRAL", null, "INR", null, null), default))
            .IsSuccess.Should().BeTrue();

        var second = await handler.Handle(new CreatePriceListCommand(code, "Central again", "CENTRAL", null, "INR", null, null), default);

        second.IsSuccess.Should().BeFalse();
        second.Error!.Code.Should().Be("conflict");
    }

    [Fact]
    public void SetPriceValidator_RejectsSellingPriceAboveMrp()
    {
        // Validation runs in the pipeline before the handler; the validator
        // itself is the unit under test here.
        var validator = new SetPriceValidator();
        var result = validator.Validate(new SetPriceCommand(Guid.NewGuid(), Guid.NewGuid(),
            300m, 330m, Today, null, null, UserId));

        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(e => e.ErrorMessage.Contains("MRP"));
    }

    [Fact]
    public async Task ValidSetPrice_WritesHistoryAndOnePriceChangedOutboxRow()
    {
        var lists = new FakePriceListRepository();
        var items = new FakePriceListItemRepository();
        var history = new FakePriceHistoryRepository();
        var uow = new FakeUnitOfWork();
        var tenant = new FakeTenantProvider(TenantId);
        var outbox = new FakeOutboxWriter();
        var list = (await new CreatePriceListHandler(lists, uow).Handle(
            new CreatePriceListCommand($"CENTRAL-{Guid.NewGuid():N}", "Central", "CENTRAL", null, "INR", null, null), default)).Value!;
        (await new ActivatePriceListHandler(lists, uow).Handle(new ActivatePriceListCommand(list.Id), default))
            .IsSuccess.Should().BeTrue();

        var skuId = Guid.NewGuid();
        var priced = await new SetPriceHandler(lists, items, history, uow, tenant, outbox).Handle(
            new SetPriceCommand(list.Id, skuId, 330m, 300m, Today, null, "Launch price", UserId), default);

        priced.IsSuccess.Should().BeTrue();
        priced.Value!.SellingPrice.Should().Be(300m);
        (await history.ListAsync(h => h.SkuId == skuId, new PaginationParams(), default)).Total.Should().Be(1);
        outbox.Events.Should().HaveCount(1);
        outbox.Events[0].EventType.Should().Be(nameof(PricingPriceChanged));
        outbox.Events[0].Payload.Should().BeOfType<PricingPriceChanged>();
        ((PricingPriceChanged)outbox.Events[0].Payload).TenantId.Should().Be(TenantId);
    }

    [Fact]
    public async Task EffectivePrice_WithActive10PercentPromotion_DiscountsTo270()
    {
        var lists = new FakePriceListRepository();
        var items = new FakePriceListItemRepository();
        var promotions = new FakePromotionRepository();
        var promotionSkus = new FakePromotionSkuRepository();
        var uow = new FakeUnitOfWork();
        var tenant = new FakeTenantProvider(TenantId);
        var outbox = new FakeOutboxWriter();

        var list = (await new CreatePriceListHandler(lists, uow).Handle(
            new CreatePriceListCommand($"CENTRAL-{Guid.NewGuid():N}", "Central", "CENTRAL", null, "INR", null, null), default)).Value!;
        (await new ActivatePriceListHandler(lists, uow).Handle(new ActivatePriceListCommand(list.Id), default))
            .IsSuccess.Should().BeTrue();

        var skuId = Guid.NewGuid();
        (await new SetPriceHandler(lists, items, new FakePriceHistoryRepository(), uow, tenant, outbox).Handle(
            new SetPriceCommand(list.Id, skuId, 330m, 300m, Today, null, null, UserId), default))
            .IsSuccess.Should().BeTrue();

        var promo = (await new CreatePromotionHandler(promotions, uow, tenant, outbox).Handle(
            new CreatePromotionCommand($"FEST-{Guid.NewGuid():N}", "Festive", "PERCENT",
                DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1)), default)).Value!;
        (await new ActivatePromotionHandler(promotions, uow).Handle(new ActivatePromotionCommand(promo.Id), default))
            .IsSuccess.Should().BeTrue();
        (await new AddPromotionSkuHandler(promotions, promotionSkus, uow).Handle(
            new AddPromotionSkuCommand(promo.Id, skuId, "PERCENT", 10m), default))
            .IsSuccess.Should().BeTrue();

        var result = await new GetEffectivePriceHandler(lists, items, promotions, promotionSkus)
            .Handle(new GetEffectivePriceQuery(skuId, null, Today), default);

        result.IsSuccess.Should().BeTrue();
        result.Value!.SellingPrice.Should().Be(300m);
        result.Value!.DiscountAmount.Should().Be(30m);
        result.Value!.FinalPrice.Should().Be(270m);
        result.Value!.AppliedPromotionCode.Should().Be(promo.Code);
    }

    [Fact]
    public async Task EffectivePrice_WithNoActiveList_ReturnsNotFound()
    {
        var result = await new GetEffectivePriceHandler(
                new FakePriceListRepository(), new FakePriceListItemRepository(),
                new FakePromotionRepository(), new FakePromotionSkuRepository())
            .Handle(new GetEffectivePriceQuery(Guid.NewGuid(), null, Today), default);

        result.IsSuccess.Should().BeFalse();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task PriceChange_RequestApproveApply_FullFlow()
    {
        var lists = new FakePriceListRepository();
        var items = new FakePriceListItemRepository();
        var history = new FakePriceHistoryRepository();
        var requests = new FakePriceChangeRequestRepository();
        var uow = new FakeUnitOfWork();
        var tenant = new FakeTenantProvider(TenantId);
        var outbox = new FakeOutboxWriter();

        var list = (await new CreatePriceListHandler(lists, uow).Handle(
            new CreatePriceListCommand($"CENTRAL-{Guid.NewGuid():N}", "Central", "CENTRAL", null, "INR", null, null), default)).Value!;
        (await new ActivatePriceListHandler(lists, uow).Handle(new ActivatePriceListCommand(list.Id), default))
            .IsSuccess.Should().BeTrue();

        var skuId = Guid.NewGuid();
        (await new SetPriceHandler(lists, items, history, uow, tenant, outbox).Handle(
            new SetPriceCommand(list.Id, skuId, 330m, 300m, Today, null, null, UserId), default))
            .IsSuccess.Should().BeTrue();

        var requested = await new RequestPriceChangeHandler(requests, uow).Handle(
            new RequestPriceChangeCommand(skuId, 280m, "Competitor cut price", MarginCheckPassed: true, UserId), default);
        requested.IsSuccess.Should().BeTrue();
        requested.Value!.Status.Should().Be(PriceChangeRequest.PendingApproval);

        var approved = await new ApprovePriceChangeHandler(requests, uow, tenant, outbox).Handle(
            new ApprovePriceChangeCommand(requested.Value!.Id, MarginCheckPassed: true, UserId), default);
        approved.IsSuccess.Should().BeTrue();
        approved.Value!.Status.Should().Be(PriceChangeRequest.Approved);
        outbox.Events.Should().Contain(e => e.EventType == nameof(PricingPriceChangeApproved));

        var applied = await new ApplyPriceChangeHandler(requests, lists, items, history, uow, tenant, outbox).Handle(
            new ApplyPriceChangeCommand(requested.Value!.Id, list.Id, UserId), default);
        applied.IsSuccess.Should().BeTrue();
        applied.Value!.Status.Should().Be(PriceChangeRequest.Applied);

        var effective = await new GetEffectivePriceHandler(lists, items,
                new FakePromotionRepository(), new FakePromotionSkuRepository())
            .Handle(new GetEffectivePriceQuery(skuId, null, Today), default);
        effective.Value!.SellingPrice.Should().Be(280m);
    }

    [Fact]
    public async Task CatalogSkuCreated_RecordedOnceInInbox()
    {
        var inbox = new FakeInboxStore();
        var handler = new CatalogSkuCreatedHandler(inbox);
        var skuId = Guid.NewGuid();
        var evt = new CatalogSkuCreated(TenantId, skuId, "SKU-TEST-001", "Colgate Toothpaste 100g", DateTimeOffset.UtcNow);

        await handler.HandleAsync(evt);
        await handler.HandleAsync(evt);

        inbox.Recorded.Should().HaveCount(1);
    }
}
