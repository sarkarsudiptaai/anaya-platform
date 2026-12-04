using Anaya.Pricing.Application;
using Anaya.Pricing.Infrastructure;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Anaya.Pricing.Tests;

/// <summary>
/// Database tests for the Pricing handlers through the real EF repositories.
/// Every test needs PostgreSQL — see <see cref="RequiresPostgresAttribute"/>.
/// </summary>
public sealed class PricingDbTests : IClassFixture<PricingTestFixture>
{
    private readonly PricingTestFixture _fixture;
    private static readonly Guid UserId = Guid.Parse("00000000-0000-0000-0000-000000000002");
    private static readonly DateOnly Today = new(2026, 11, 21);

    public PricingDbTests(PricingTestFixture fixture)
    {
        _fixture = fixture;
    }

    [RequiresPostgres]
    public async Task SetPrice_ThroughRealRepositories_WritesPriceChangedOutboxRow()
    {
        using var db = _fixture.CreateDbContext();
        var (lists, items, history, uow, outbox, tenant) = CreateInfra(db);
        var list = (await new CreatePriceListHandler(lists, uow).Handle(new CreatePriceListCommand(
            $"CENTRAL-{Guid.NewGuid():N}", "Central", "CENTRAL", null, "INR", null, null), default)).Value!;
        (await new ActivatePriceListHandler(lists, uow).Handle(new ActivatePriceListCommand(list.Id), default))
            .IsSuccess.Should().BeTrue();

        var skuId = Guid.NewGuid();
        var setPrice = new SetPriceHandler(lists, items, history, uow, tenant, outbox);
        var priced = await setPrice.Handle(new SetPriceCommand(list.Id, skuId,
            330m, 300m, Today, null, "Launch price", UserId), default);
        priced.IsSuccess.Should().BeTrue();

        var outboxRows = await db.OutboxEvents
            .Where(e => e.TenantId == _fixture.TenantId && e.AggregateId == priced.Value!.Id)
            .ToListAsync();
        outboxRows.Should().HaveCount(1);
        outboxRows[0].EventType.Should().Be(nameof(PricingPriceChanged));
    }

    [RequiresPostgres]
    public async Task GetEffectivePrice_ThroughRealRepositories_ReturnsSetPrice()
    {
        using var db = _fixture.CreateDbContext();
        var (lists, items, history, uow, outbox, tenant) = CreateInfra(db);
        var list = (await new CreatePriceListHandler(lists, uow).Handle(new CreatePriceListCommand(
            $"CENTRAL-{Guid.NewGuid():N}", "Central", "CENTRAL", null, "INR", null, null), default)).Value!;
        (await new ActivatePriceListHandler(lists, uow).Handle(new ActivatePriceListCommand(list.Id), default))
            .IsSuccess.Should().BeTrue();

        var skuId = Guid.NewGuid();
        var setPrice = new SetPriceHandler(lists, items, history, uow, tenant, outbox);
        (await setPrice.Handle(new SetPriceCommand(list.Id, skuId,
            330m, 300m, Today, null, null, UserId), default)).IsSuccess.Should().BeTrue();

        var effective = new GetEffectivePriceHandler(lists, items,
            new EfPromotionRepository(db), new EfPromotionSkuRepository(db));
        var result = await effective.Handle(new GetEffectivePriceQuery(skuId, null, Today), default);

        result.IsSuccess.Should().BeTrue();
        result.Value!.SellingPrice.Should().Be(300m);
        result.Value!.FinalPrice.Should().Be(300m);
        result.Value!.DiscountAmount.Should().Be(0m);
    }

    [RequiresPostgres]
    public async Task CatalogSkuCreated_RecordedOnceInInbox()
    {
        using var db = _fixture.CreateDbContext();
        var inbox = new EfInboxStore(db);
        var handler = new CatalogSkuCreatedHandler(inbox);
        var evt = new CatalogSkuCreated(_fixture.TenantId, Guid.NewGuid(), "SKU-TEST-001",
            "Colgate Toothpaste 100g", DateTimeOffset.UtcNow);

        await handler.HandleAsync(evt);
        var second = await inbox.TryRecordAsync(
            $"CatalogSkuCreated:{evt.SkuId}:{evt.OccurredAt:O}", evt.TenantId);

        second.Should().BeFalse();
        var rows = await db.InboxEvents.IgnoreQueryFilters()
            .Where(e => e.TenantId == _fixture.TenantId).ToListAsync();
        rows.Should().HaveCount(1);
        rows[0].Status.Should().Be("PROCESSED");
    }

    private (EfPriceListRepository, EfPriceListItemRepository, EfPriceHistoryRepository,
        IPricingUnitOfWork, PricingOutboxWriter, ITenantProvider) CreateInfra(PricingDbContext db)
    {
        // The outbox writer and the event payloads must stamp the fixture
        // tenant, or the outbox rows would land under the dev default tenant
        // and the assertions below (filtered on the fixture tenant) would
        // miss them. The UnitOfWork IS the DbContext (Identity's shape).
        var tenant = new FixedTenantProvider(_fixture.TenantId);
        return (
            new EfPriceListRepository(db),
            new EfPriceListItemRepository(db),
            new EfPriceHistoryRepository(db),
            db,
            new PricingOutboxWriter(db, tenant),
            tenant);
    }
}
