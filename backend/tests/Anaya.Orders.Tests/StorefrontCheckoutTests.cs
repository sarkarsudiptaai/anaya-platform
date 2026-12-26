using System.Collections;
using System.Linq.Expressions;
using Anaya.Orders.Application;
using Anaya.Orders.Domain;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Query;
using Xunit;

namespace Anaya.Orders.Tests;

/// <summary>
/// C7 storefront COD checkout handler tests: server price/tax/ATP
/// authority (fake authority seam), honest 409/422 with lineErrors and
/// no partial order, slot booking + release, idempotent replay,
/// loyalty-deferred rejection, cancel/reorder/slots. In-memory fake
/// DbSets (async-queryable) — no database, same spirit as HandlerTests.
/// </summary>
public sealed class StorefrontCheckoutTests
{
    private readonly Guid _tenant = Guid.NewGuid();
    private readonly Guid _customer = Guid.NewGuid();
    private readonly Guid _store = Guid.NewGuid();
    private readonly Guid _sku = Guid.NewGuid();
    private readonly Guid _sku2 = Guid.NewGuid();

    private sealed class FakeAuthority : IStorefrontCheckoutAuthority
    {
        public Dictionary<Guid, StorefrontAuthorityLine> Lines { get; } = new();
        public bool Unavailable { get; set; }
        public StorefrontAddressSnapshot? Address { get; set; }

        public Task<Result<IReadOnlyList<StorefrontAuthorityLine>>> ResolveLinesAsync(
            Guid tenantId, Guid storeId, IReadOnlyList<Guid> skuIds,
            CancellationToken ct = default) =>
            Task.FromResult(Unavailable
                ? Result<IReadOnlyList<StorefrontAuthorityLine>>.Failure(
                    Errors.Validation("down"))
                : Result<IReadOnlyList<StorefrontAuthorityLine>>.Success(
                    skuIds.Select(id => Lines.TryGetValue(id, out var line)
                        ? line
                        : new StorefrontAuthorityLine(
                            id, false, null, null, 0m, null, 0m)).ToList()));

        public Task<Result<StorefrontAddressSnapshot?>> ResolveAddressAsync(
            Guid addressId, string? bearerToken, CancellationToken ct = default) =>
            Task.FromResult(Result<StorefrontAddressSnapshot?>.Success(Address));

        public bool ReserveConflict { get; set; }
        public int LoyaltyBalance { get; set; } = 1000;
        public List<Guid> Released { get; } = new();
        public List<int> Redeemed { get; } = new();
        public List<int> Reversed { get; } = new();

        public Task<Result<bool>> ReserveStockAsync(Guid tenantId, Guid storeId,
            Guid orderId, IReadOnlyList<StorefrontCheckoutLineResponse> lines,
            CancellationToken ct = default) =>
            Task.FromResult(ReserveConflict
                ? Result<bool>.Failure(Errors.Conflict("gone"))
                : Result<bool>.Success(true));

        public Task ReleaseStockAsync(Guid tenantId, Guid orderId,
            CancellationToken ct = default)
        { Released.Add(orderId); return Task.CompletedTask; }

        public Task<Result<StorefrontLoyaltyQuote>> QuoteLoyaltyAsync(
            string? bearerToken, int points, CancellationToken ct = default) =>
            Task.FromResult(Result<StorefrontLoyaltyQuote>.Success(
                new StorefrontLoyaltyQuote(points, 0.25m, points * 0.25m,
                    LoyaltyBalance, points <= LoyaltyBalance, null)));

        public Task<Result<StorefrontLoyaltyRedeem>> RedeemLoyaltyAsync(
            string? bearerToken, int points, Guid orderId,
            string idempotencyKey, CancellationToken ct = default)
        {
            Redeemed.Add(points);
            return Task.FromResult(Result<StorefrontLoyaltyRedeem>.Success(
                new StorefrontLoyaltyRedeem(points, points * 0.25m,
                    LoyaltyBalance - points, false)));
        }

        public Task ReverseLoyaltyAsync(string? bearerToken, int points,
            Guid orderId, string idempotencyKey, CancellationToken ct = default)
        { Reversed.Add(points); return Task.CompletedTask; }
    }

    private sealed class FakeOutbox : IOutboxWriter
    {
        public List<(string Aggregate, Guid Id, string Event, object Payload)> Written
            { get; } = new();

        public Task AddAsync(string aggregateType, Guid aggregateId,
            string eventType, object payload, CancellationToken ct = default)
        {
            Written.Add((aggregateType, aggregateId, eventType, payload));
            return Task.CompletedTask;
        }
    }

    private sealed class World
    {
        public FakeDbContext Db { get; } = new();
        public FakeAuthority Authority { get; } = new();
        public FakeOutbox Outbox { get; } = new();
        public StorefrontCheckoutOptions Options { get; } = new();

        public PlaceStorefrontCheckoutCommandHandler Place() =>
            new(Db, Authority, Outbox, Options);
        public QuoteStorefrontCheckoutCommandHandler Quote() =>
            new(Db, Authority);
        public CancelStorefrontOrderCommandHandler Cancel() =>
            new(Db, Outbox);
        public ReorderStorefrontOrderCommandHandler Reorder() =>
            new(Db, Authority);
        public GetStorefrontDeliverySlotsQueryHandler Slots() => new(Db);
    }

    private World Seed(decimal atp = 10m, int slotCapacity = 2,
        bool serviceable = true, bool chargeRule = true)
    {
        var world = new World();
        world.Authority.Lines[_sku] = new StorefrontAuthorityLine(
            _sku, true, 118m, 18m, 0m, "2106", atp);
        world.Authority.Lines[_sku2] = new StorefrontAuthorityLine(
            _sku2, true, 50m, 0m, 0m, "0401", atp);
        var slot = DeliverySlot.Create(_store,
            DateOnly.FromDateTime(DateTime.UtcNow).AddDays(1),
            new TimeOnly(10, 0), new TimeOnly(12, 0), slotCapacity).Value!;
        slot.TenantId = _tenant;
        world.Db.DeliverySlots.Add(slot);
        if (serviceable)
        {
            var area = ServiceableArea.Create("700001", _store, "Central").Value!;
            area.TenantId = _tenant;
            world.Db.ServiceableAreas.Add(area);
        }

        if (chargeRule)
        {
            var rule = DeliveryChargeRule.Create(
                "STD", 40m, 499m, 20m, 0m, 0m).Value!;
            rule.TenantId = _tenant;
            rule.CreatedAt = DateTimeOffset.UtcNow;
            world.Db.DeliveryChargeRules.Add(rule);
        }

        return world;
    }

    private StorefrontCheckoutRequest Request(World world,
        decimal quantity = 2m, string key = "key-1",
        int? loyalty = null, string payment = "COD",
        string pincode = "700001", Guid? slotId = null) => new(
        _tenant, _store, key,
        [new StorefrontCheckoutLineRequest(_sku, quantity)],
        null,
        new StorefrontCheckoutAddressRequest(
            "Test User", "9876543210", "1 Main Road", null,
            "Kolkata", "West Bengal", pincode),
        slotId ?? world.Db.DeliverySlots.First().Id, null,
        pincode, payment, loyalty);

    [Fact]
    public async Task Checkout_PlacesConfirmedCodOrder_ServerTotals_SlotBooked_EventEmitted()
    {
        var world = Seed();
        var outcome = await world.Place().Handle(
            new PlaceStorefrontCheckoutCommand(
                _customer, _tenant, "token", Request(world)),
            CancellationToken.None);

        outcome.IsSuccess.Should().BeTrue();
        var value = outcome.Value!;
        value.Status.Should().Be(Order.Confirmed);
        value.OrderNumber.Should().StartWith("SF-");
        value.Subtotal.Should().Be(236m);          // 2 x 118 tax-inclusive
        value.TaxTotal.Should().Be(36m);           // GST inside 236 @18%
        value.DeliveryCharge.Should().Be(60m);     // 40 flat + 20 COD fee
        value.CodFee.Should().Be(20m);
        value.LoyaltyDiscount.Should().Be(0m);
        value.GrandTotal.Should().Be(296m);
        value.Currency.Should().Be("INR");
        value.PaymentMethod.Should().Be("COD");
        value.IdempotentReplay.Should().BeFalse();

        var order = world.Db.Orders.Single();
        order.CustomerId.Should().Be(_customer);
        order.PaymentMode.Should().Be(Order.Cod);
        order.FulfilmentType.Should().Be(Order.HomeDelivery);
        order.TotalAmount.Should().Be(296m);
        world.Db.OrderLines.Single().TaxRatePercent.Should().Be(18m);
        world.Db.DeliverySlots.Single().BookedCount.Should().Be(1);
        world.Db.Channels.Single().Code.Should().Be("STOREFRONT");
        var evt = world.Outbox.Written.Should().ContainSingle().Subject;
        evt.Event.Should().Be(nameof(OrderConfirmed));
        ((OrderConfirmed)evt.Payload).StoreId.Should().Be(_store);
    }

    [Fact]
    public async Task Checkout_IdempotentReplay_ReturnsOriginal_NoSecondOrderOrBooking()
    {
        var world = Seed();
        var first = await world.Place().Handle(
            new PlaceStorefrontCheckoutCommand(
                _customer, _tenant, "token", Request(world)),
            CancellationToken.None);
        // Stock disappears after placement; replay must still succeed.
        world.Authority.Lines[_sku] = world.Authority.Lines[_sku] with { Atp = 0m };
        var second = await world.Place().Handle(
            new PlaceStorefrontCheckoutCommand(
                _customer, _tenant, "token", Request(world)),
            CancellationToken.None);

        second.IsSuccess.Should().BeTrue();
        second.Value!.OrderId.Should().Be(first.Value!.OrderId);
        second.Value.IdempotentReplay.Should().BeTrue();
        second.Value.GrandTotal.Should().Be(first.Value.GrandTotal);
        world.Db.Orders.Should().ContainSingle();
        world.Db.DeliverySlots.Single().BookedCount.Should().Be(1);
        world.Outbox.Written.Should().ContainSingle();
    }

    [Fact]
    public async Task Checkout_InsufficientAtp_409LineErrors_NoPartialOrder()
    {
        var world = Seed(atp: 1m);
        var outcome = await world.Place().Handle(
            new PlaceStorefrontCheckoutCommand(
                _customer, _tenant, "token", Request(world, quantity: 2m)),
            CancellationToken.None);

        outcome.IsSuccess.Should().BeFalse();
        outcome.Error!.Status.Should().Be(409);
        outcome.Error.Code.Should().Be("INSUFFICIENT_STOCK");
        outcome.Error.LineErrors.Should().ContainSingle()
            .Which.AvailableQty.Should().Be(1m);
        world.Db.Orders.Should().BeEmpty();
        world.Db.DeliverySlots.Single().BookedCount.Should().Be(0);
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task Checkout_UnserviceablePincode_422_NoOrder()
    {
        var world = Seed(serviceable: false);
        var outcome = await world.Place().Handle(
            new PlaceStorefrontCheckoutCommand(
                _customer, _tenant, "token", Request(world)),
            CancellationToken.None);
        outcome.Error!.Status.Should().Be(422);
        outcome.Error.Code.Should().Be("UNSERVICEABLE_PINCODE");
        world.Db.Orders.Should().BeEmpty();
    }

    [Fact]
    public async Task Checkout_SlotFull_409_NoOrder()
    {
        var world = Seed(slotCapacity: 1);
        world.Db.DeliverySlots.Single().Book().IsSuccess.Should().BeTrue();
        var outcome = await world.Place().Handle(
            new PlaceStorefrontCheckoutCommand(
                _customer, _tenant, "token", Request(world)),
            CancellationToken.None);
        outcome.Error!.Status.Should().Be(409);
        outcome.Error.Code.Should().Be("SLOT_FULL");
        world.Db.Orders.Should().BeEmpty();
    }

    [Fact]
    public async Task Checkout_LoyaltyRedeem_DiscountsTotal_AndRedeemsPoints()
    {
        var world = Seed();
        var outcome = await world.Place().Handle(
            new PlaceStorefrontCheckoutCommand(
                _customer, _tenant, "token", Request(world, loyalty: 100)),
            CancellationToken.None);
        outcome.IsSuccess.Should().BeTrue();
        outcome.Value!.LoyaltyDiscount.Should().Be(25m); // 100 x 0.25
        outcome.Value.GrandTotal.Should().Be(271m);      // 296 - 25
        world.Db.Orders.Single().LoyaltyPointsRedeemed.Should().Be(100);
        world.Db.Orders.Single().TotalAmount.Should().Be(271m);
        world.Authority.Redeemed.Should().Equal(100);
        world.Authority.Released.Should().BeEmpty();
    }

    [Fact]
    public async Task Checkout_LoyaltyInsufficient_422_ReleasesReserve_NoOrder()
    {
        var world = Seed();
        world.Authority.LoyaltyBalance = 50;
        var outcome = await world.Place().Handle(
            new PlaceStorefrontCheckoutCommand(
                _customer, _tenant, "token", Request(world, loyalty: 100)),
            CancellationToken.None);
        outcome.Error!.Status.Should().Be(422);
        outcome.Error.Code.Should().Be("LOYALTY_INSUFFICIENT");
        world.Db.Orders.Should().BeEmpty();
        world.Authority.Released.Should().ContainSingle();
        world.Authority.Redeemed.Should().BeEmpty();
    }

    [Fact]
    public async Task Checkout_ReserveConflict_409_NoOrder()
    {
        var world = Seed();
        world.Authority.ReserveConflict = true;
        var outcome = await world.Place().Handle(
            new PlaceStorefrontCheckoutCommand(
                _customer, _tenant, "token", Request(world)),
            CancellationToken.None);
        outcome.Error!.Status.Should().Be(409);
        outcome.Error.Code.Should().Be("INSUFFICIENT_STOCK");
        world.Db.Orders.Should().BeEmpty();
    }

    [Fact]
    public async Task Checkout_OnlinePayment_And_TenantMismatch_Rejected()
    {
        var world = Seed();
        var online = await world.Place().Handle(
            new PlaceStorefrontCheckoutCommand(
                _customer, _tenant, "token", Request(world, payment: "UPI")),
            CancellationToken.None);
        online.Error!.Code.Should().Be("PAYMENT_METHOD_UNSUPPORTED");

        var mismatched = Request(world) with { TenantId = Guid.NewGuid() };
        var outcome = await world.Place().Handle(
            new PlaceStorefrontCheckoutCommand(
                _customer, _tenant, "token", mismatched),
            CancellationToken.None);
        outcome.Error!.Code.Should().Be("TENANT_MISMATCH");
        world.Db.Orders.Should().BeEmpty();
    }

    [Fact]
    public async Task Checkout_PriceOrTaxUnavailable_422LineErrors_AuthorityDown_503()
    {
        var world = Seed();
        world.Authority.Lines[_sku] =
            world.Authority.Lines[_sku] with { UnitPrice = null };
        var noPrice = await world.Place().Handle(
            new PlaceStorefrontCheckoutCommand(
                _customer, _tenant, "token", Request(world)),
            CancellationToken.None);
        noPrice.Error!.Status.Should().Be(422);
        noPrice.Error.LineErrors.Single().Code.Should().Be("PRICE_UNAVAILABLE");

        world.Authority.Lines[_sku] =
            world.Authority.Lines[_sku] with { UnitPrice = 118m, TaxPercent = null };
        var noTax = await world.Place().Handle(
            new PlaceStorefrontCheckoutCommand(
                _customer, _tenant, "token", Request(world)),
            CancellationToken.None);
        noTax.Error!.LineErrors.Single().Code.Should().Be("TAX_UNAVAILABLE");

        world.Authority.Unavailable = true;
        var down = await world.Place().Handle(
            new PlaceStorefrontCheckoutCommand(
                _customer, _tenant, "token", Request(world)),
            CancellationToken.None);
        down.Error!.Status.Should().Be(503);
        down.Error.Code.Should().Be("AUTHORITY_UNAVAILABLE");
        world.Db.Orders.Should().BeEmpty();
    }

    [Fact]
    public async Task Quote_TotalsWithoutReserving_FreeAboveWaivesFlatNotCodFee()
    {
        var world = Seed();
        var quote = await world.Quote().Handle(
            new QuoteStorefrontCheckoutCommand(
                _customer, _tenant, "token", Request(world, quantity: 5m)),
            CancellationToken.None);

        quote.IsSuccess.Should().BeTrue();
        quote.Value!.Subtotal.Should().Be(590m);
        quote.Value.DeliveryCharge.Should().Be(20m); // free above 499, COD fee stays
        quote.Value.GrandTotal.Should().Be(610m);
        quote.Value.Available.Should().BeTrue();
        world.Db.Orders.Should().BeEmpty();
        world.Db.DeliverySlots.Single().BookedCount.Should().Be(0);
    }

    [Fact]
    public async Task Quote_InsufficientStock_200AvailableFalseWithLineErrors()
    {
        var world = Seed(atp: 1m);
        var quote = await world.Quote().Handle(
            new QuoteStorefrontCheckoutCommand(
                _customer, _tenant, "token", Request(world, quantity: 3m)),
            CancellationToken.None);
        quote.IsSuccess.Should().BeTrue();
        quote.Value!.Available.Should().BeFalse();
        quote.Value.LineErrors.Single().Code.Should().Be("INSUFFICIENT_STOCK");
        quote.Value.LineErrors.Single().AvailableQty.Should().Be(1m);
    }

    [Fact]
    public async Task DeliverySlots_ServiceableChargeAndRemaining()
    {
        var world = Seed();
        var date = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(1);
        var outcome = await world.Slots().Handle(
            new GetStorefrontDeliverySlotsQuery(
                _tenant, _tenant, _store, "700001", date),
            CancellationToken.None);
        outcome.IsSuccess.Should().BeTrue();
        outcome.Value!.Serviceable.Should().BeTrue();
        outcome.Value.DeliveryCharge.Should().Be(60m);
        outcome.Value.FreeAboveAmount.Should().Be(499m);
        outcome.Value.Slots.Should().ContainSingle()
            .Which.Remaining.Should().Be(2);
    }

    [Fact]
    public async Task Cancel_OwnPreDispatch_ReleasesSlotAndEmitsReleaseLeg_Idempotent()
    {
        var world = Seed();
        var placed = await world.Place().Handle(
            new PlaceStorefrontCheckoutCommand(
                _customer, _tenant, "token", Request(world)),
            CancellationToken.None);
        var orderId = placed.Value!.OrderId;

        var cancelled = await world.Cancel().Handle(
            new CancelStorefrontOrderCommand(_customer, _tenant, orderId),
            CancellationToken.None);
        cancelled.IsSuccess.Should().BeTrue();
        cancelled.Value!.Status.Should().Be(Order.Cancelled);
        world.Db.DeliverySlots.Single().BookedCount.Should().Be(0);
        var release = world.Outbox.Written
            .Single(w => w.Event == nameof(OrderCancelled));
        ((OrderCancelled)release.Payload).WasConfirmed.Should().BeTrue();

        var again = await world.Cancel().Handle(
            new CancelStorefrontOrderCommand(_customer, _tenant, orderId),
            CancellationToken.None);
        again.IsSuccess.Should().BeTrue();
        world.Outbox.Written.Count(w => w.Event == nameof(OrderCancelled))
            .Should().Be(1);
    }

    [Fact]
    public async Task Cancel_OtherCustomer_404_And_Dispatched_409()
    {
        var world = Seed();
        var placed = await world.Place().Handle(
            new PlaceStorefrontCheckoutCommand(
                _customer, _tenant, "token", Request(world)),
            CancellationToken.None);
        var orderId = placed.Value!.OrderId;

        var other = await world.Cancel().Handle(
            new CancelStorefrontOrderCommand(Guid.NewGuid(), _tenant, orderId),
            CancellationToken.None);
        other.Error!.Status.Should().Be(404);

        var order = world.Db.Orders.Single();
        order.Allocate().IsSuccess.Should().BeTrue();
        order.MarkPicked().IsSuccess.Should().BeTrue();
        order.MarkPacked().IsSuccess.Should().BeTrue();
        order.MarkDispatched().IsSuccess.Should().BeTrue();
        var dispatched = await world.Cancel().Handle(
            new CancelStorefrontOrderCommand(_customer, _tenant, orderId),
            CancellationToken.None);
        dispatched.Error!.Status.Should().Be(409);
        dispatched.Error.Code.Should().Be("ORDER_NOT_CANCELLABLE");
    }

    [Fact]
    public async Task Reorder_CurrentPricesAvailability_NoOrderPlaced()
    {
        var world = Seed();
        var placed = await world.Place().Handle(
            new PlaceStorefrontCheckoutCommand(
                _customer, _tenant, "token", Request(world)),
            CancellationToken.None);
        world.Authority.Lines[_sku] = world.Authority.Lines[_sku] with
        {
            UnitPrice = 100m, Atp = 1m,
        };

        var reorder = await world.Reorder().Handle(
            new ReorderStorefrontOrderCommand(
                _customer, _tenant, placed.Value!.OrderId),
            CancellationToken.None);
        reorder.IsSuccess.Should().BeTrue();
        reorder.Value!.Lines.Single().UnitPrice.Should().Be(100m);
        reorder.Value.Lines.Single().Available.Should().BeFalse();
        reorder.Value.AllAvailable.Should().BeFalse();
        reorder.Value.LineErrors.Single().Code.Should().Be("INSUFFICIENT_STOCK");
        world.Db.Orders.Should().ContainSingle(); // reorder placed nothing
    }

    [Fact]
    public async Task Checkout_SavedAddressId_ResolvesOwnAddress()
    {
        var world = Seed();
        world.Authority.Address = new StorefrontAddressSnapshot(
            "Saved User", "9000000000", "2 Lake Road", null,
            "Kolkata", "West Bengal", "700001");
        var request = Request(world) with
        {
            AddressId = Guid.NewGuid(), Address = null,
        };
        var outcome = await world.Place().Handle(
            new PlaceStorefrontCheckoutCommand(
                _customer, _tenant, "token", request),
            CancellationToken.None);
        outcome.IsSuccess.Should().BeTrue();
        world.Db.Orders.Single().DeliveryName.Should().Be("Saved User");
    }

    // ------------------------------------------------------ fake DbSets

    private sealed class FakeDbContext : IOrdersDbContext
    {
        public DbSet<Channel> Channels { get; } = new TestDbSet<Channel>();
        public DbSet<B2bCustomer> B2bCustomers { get; } = new TestDbSet<B2bCustomer>();
        public DbSet<Order> Orders { get; } = new TestDbSet<Order>();
        public DbSet<OrderLine> OrderLines { get; } = new TestDbSet<OrderLine>();
        public DbSet<CreditCheck> CreditChecks { get; } = new TestDbSet<CreditCheck>();
        public DbSet<Fulfilment> Fulfilments { get; } = new TestDbSet<Fulfilment>();
        public DbSet<FulfilmentLine> FulfilmentLines { get; } = new TestDbSet<FulfilmentLine>();
        public DbSet<Delivery> Deliveries { get; } = new TestDbSet<Delivery>();
        public DbSet<DeliverySlot> DeliverySlots { get; } = new TestDbSet<DeliverySlot>();
        public DbSet<ServiceableArea> ServiceableAreas { get; } = new TestDbSet<ServiceableArea>();
        public DbSet<DeliveryChargeRule> DeliveryChargeRules { get; } = new TestDbSet<DeliveryChargeRule>();
        public DbSet<OrderInvoice> OrderInvoices { get; } = new TestDbSet<OrderInvoice>();
        public DbSet<OrderInvoiceLine> OrderInvoiceLines { get; } = new TestDbSet<OrderInvoiceLine>();
        public DbSet<DispatchDocument> DispatchDocuments { get; } = new TestDbSet<DispatchDocument>();
        public DbSet<DeliveryLine> DeliveryLines { get; } = new TestDbSet<DeliveryLine>();
        public DbSet<CodCollection> CodCollections { get; } = new TestDbSet<CodCollection>();
        public DbSet<CourierSettlement> CourierSettlements { get; } = new TestDbSet<CourierSettlement>();
        public DbSet<CourierSettlementLine> CourierSettlementLines { get; } = new TestDbSet<CourierSettlementLine>();
        public DbSet<PickupRequest> PickupRequests { get; } = new TestDbSet<PickupRequest>();
        public DbSet<NotificationLog> NotificationLogs { get; } = new TestDbSet<NotificationLog>();
        public DbSet<ChannelOrderImport> ChannelOrderImports { get; } = new TestDbSet<ChannelOrderImport>();
        public DbSet<OrderLineSubstitution> OrderLineSubstitutions { get; } = new TestDbSet<OrderLineSubstitution>();
        public DbSet<OutboxEvent> OutboxEvents { get; } = new TestDbSet<OutboxEvent>();
        public DbSet<InboxEvent> InboxEvents { get; } = new TestDbSet<InboxEvent>();

        public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(1);
    }

    private sealed class TestDbSet<T> : DbSet<T>, IQueryable<T>,
        IAsyncEnumerable<T> where T : class
    {
        private readonly List<T> _data = new();
        private readonly IQueryable<T> _query;

        public TestDbSet()
        {
            _query = new TestAsyncEnumerable<T>(_data);
        }

        public override Microsoft.EntityFrameworkCore.Metadata.IEntityType EntityType =>
            null!;

        public override Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry<T>
            Add(T entity)
        {
            _data.Add(entity);
            return null!;
        }

        Type IQueryable.ElementType => _query.ElementType;
        Expression IQueryable.Expression => _query.Expression;
        IQueryProvider IQueryable.Provider => new TestAsyncQueryProvider<T>(
            _query.Provider);

        IEnumerator<T> IEnumerable<T>.GetEnumerator() => _data.GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => _data.GetEnumerator();

        public override IAsyncEnumerator<T> GetAsyncEnumerator(
            CancellationToken cancellationToken = default) =>
            new TestAsyncEnumerator<T>(_data.GetEnumerator());
    }

    private sealed class TestAsyncEnumerable<T> : EnumerableQuery<T>,
        IAsyncEnumerable<T>, IQueryable<T>
    {
        public TestAsyncEnumerable(IEnumerable<T> enumerable) : base(enumerable) { }
        public TestAsyncEnumerable(Expression expression) : base(expression) { }

        public IAsyncEnumerator<T> GetAsyncEnumerator(
            CancellationToken cancellationToken = default) =>
            new TestAsyncEnumerator<T>(this.AsEnumerable().GetEnumerator());

        IQueryProvider IQueryable.Provider => new TestAsyncQueryProvider<T>(this);
    }

    private sealed class TestAsyncEnumerator<T>(IEnumerator<T> inner)
        : IAsyncEnumerator<T>
    {
        public T Current => inner.Current;
        public ValueTask<bool> MoveNextAsync() =>
            ValueTask.FromResult(inner.MoveNext());
        public ValueTask DisposeAsync()
        {
            inner.Dispose();
            return ValueTask.CompletedTask;
        }
    }

    private sealed class TestAsyncQueryProvider<TEntity>(
        IQueryProvider inner) : IAsyncQueryProvider
    {
        public IQueryable CreateQuery(Expression expression) =>
            new TestAsyncEnumerable<TEntity>(expression);

        public IQueryable<TElement> CreateQuery<TElement>(Expression expression) =>
            new TestAsyncEnumerable<TElement>(expression);

        public object? Execute(Expression expression) => inner.Execute(expression);

        public TResult Execute<TResult>(Expression expression) =>
            inner.Execute<TResult>(expression);

        public TResult ExecuteAsync<TResult>(Expression expression,
            CancellationToken cancellationToken = default)
        {
            var resultType = typeof(TResult).GetGenericArguments()[0];
            var execute = typeof(IQueryProvider).GetMethods()
                .Single(m => m.Name == nameof(IQueryProvider.Execute)
                    && m.IsGenericMethod)
                .MakeGenericMethod(resultType);
            var result = execute.Invoke(inner, [expression]);
            return (TResult)typeof(Task).GetMethod(nameof(Task.FromResult))!
                .MakeGenericMethod(resultType)
                .Invoke(null, [result])!;
        }
    }
}
