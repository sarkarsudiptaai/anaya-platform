using Anaya.Orders.Application;
using Anaya.Orders.Application.Commands.Deliveries;
using Anaya.Orders.Application.Commands.DeliveryCycle;
using Anaya.Orders.Application.Commands.Orders;
using Anaya.Orders.Application.Repositories;
using Anaya.Orders.Domain;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentAssertions;
using Xunit;

namespace Anaya.Orders.Tests;

/// <summary>
/// Slice 9 (E7) billing/delivery/POD/settlement facts. Handler tests use
/// the same in-memory fakes as HandlerTests; domain facts cover guards.
/// dotnet test cannot run in this VM — these are harness-executed via
/// reflection and must run on Babi's machine (ORDERS_EXIT_CHECK §7).
/// </summary>
public sealed class Slice9DeliveryTests
{
    private static readonly Guid TenantId = Guid.NewGuid();
    private static readonly Guid StoreId = Guid.NewGuid();
    private static readonly Guid SkuId = Guid.NewGuid();

    private sealed class Repo<T> : InMemoryRepository<T> where T : class { }
    private sealed class SlotRepo : InMemoryRepository<DeliverySlot>, IDeliverySlotRepository { }
    private sealed class AreaRepo : InMemoryRepository<ServiceableArea>, IServiceableAreaRepository { }
    private sealed class RuleRepo : InMemoryRepository<DeliveryChargeRule>, IDeliveryChargeRuleRepository { }
    private sealed class InvoiceRepo : InMemoryRepository<OrderInvoice>, IOrderInvoiceRepository { }
    private sealed class InvoiceLineRepo : InMemoryRepository<OrderInvoiceLine>, IOrderInvoiceLineRepository { }
    private sealed class DocRepo : InMemoryRepository<DispatchDocument>, IDispatchDocumentRepository { }
    private sealed class DeliveryLineRepo : InMemoryRepository<DeliveryLine>, IDeliveryLineRepository { }
    private sealed class CodRepo : InMemoryRepository<CodCollection>, ICodCollectionRepository { }
    private sealed class SettlementRepo : InMemoryRepository<CourierSettlement>, ICourierSettlementRepository { }
    private sealed class SettlementLineRepo : InMemoryRepository<CourierSettlementLine>, ICourierSettlementLineRepository { }
    private sealed class PickupRepo : InMemoryRepository<PickupRequest>, IPickupRequestRepository { }
    private sealed class NotifRepo : InMemoryRepository<NotificationLog>, INotificationLogRepository { }
    private sealed class ImportRepo : InMemoryRepository<ChannelOrderImport>, IChannelOrderImportRepository { }
    private sealed class SubRepo : InMemoryRepository<OrderLineSubstitution>, IOrderLineSubstitutionRepository { }

    private sealed class World
    {
        public FakeOrderRepository Orders { get; } = new(new List<Order>());
        public FakeOrderLineRepository Lines { get; } = new(new List<OrderLine>());
        public FakeFulfilmentRepository Fulfilments { get; } = new(new List<Fulfilment>());
        public FakeFulfilmentLineRepository FulfilmentLines { get; } = new(new List<FulfilmentLine>());
        public FakeDeliveryRepository Deliveries { get; } = new(new List<Delivery>());
        public FakeChannelRepository Channels { get; } = new(new List<Channel>());
        public FakeB2bCustomerRepository Customers { get; } = new(new List<B2bCustomer>());
        public SlotRepo Slots { get; } = new();
        public AreaRepo Areas { get; } = new();
        public RuleRepo Rules { get; } = new();
        public InvoiceRepo Invoices { get; } = new();
        public InvoiceLineRepo InvoiceLines { get; } = new();
        public DocRepo Docs { get; } = new();
        public DeliveryLineRepo DeliveryLines { get; } = new();
        public CodRepo Cod { get; } = new();
        public SettlementRepo Settlements { get; } = new();
        public SettlementLineRepo SettlementLines { get; } = new();
        public PickupRepo Pickups { get; } = new();
        public NotifRepo Notifications { get; } = new();
        public ImportRepo Imports { get; } = new();
        public SubRepo Subs { get; } = new();
        public FakeUnitOfWork Uow { get; } = new();
        public RecordingOutboxWriter Outbox { get; } = new();
        public ITenantProvider Tenant => new FixedTenantProvider(TenantId);
        public Guid ActorId { get; } = Guid.NewGuid();
        public IActorProvider Actor => new FixedActorProvider(ActorId);

        public World()
        {
            foreach (var flush in new Action[]
            {
                Orders.Flush, Lines.Flush, Fulfilments.Flush, FulfilmentLines.Flush,
                Deliveries.Flush, Channels.Flush, Customers.Flush, Slots.Flush,
                Areas.Flush, Rules.Flush, Invoices.Flush, InvoiceLines.Flush,
                Docs.Flush, DeliveryLines.Flush, Cod.Flush, Settlements.Flush,
                SettlementLines.Flush, Pickups.Flush, Notifications.Flush,
                Imports.Flush, Subs.Flush,
            }) Uow.RegisterFlush(flush);
        }

        /// <summary>Order PACKED→DISPATCHED with one line, fulfilment dispatched, delivery IN_TRANSIT.</summary>
        public (Order Order, OrderLine Line, Fulfilment Fulfilment, Delivery Delivery)
            SeedDispatched(decimal qty = 2, decimal price = 66, decimal? tax = 5,
                string paymentMode = "PREPAID")
        {
            var channel = Channel.Create("HOME", "Home delivery").Value!;
            Channels.Seed(channel);
            var order = Order.Create("ORD-S9-" + Guid.NewGuid().ToString("N")[..6],
                channel.Id, null, null, StoreId, DateOnly.FromDateTime(DateTime.UtcNow),
                Guid.NewGuid().ToString()).Value!;
            var line = OrderLine.Create(order.Id, SkuId, qty, price, tax, "0401").Value!;
            order.Recalculate(new[] { line });
            if (paymentMode == "COD")
                order.SetDeliveryDetails("HOME_DELIVERY", "COD", "STORE", "Babi",
                    "9999999999", "Main Road", "Kolkata", "700001", null, null,
                    Guid.NewGuid(), 40, 10, null);
            order.Confirm(); order.Allocate(); order.MarkPicked(); order.MarkPacked();
            order.MarkDispatched();
            line.AllocateAll(); line.Fulfil(qty);
            var fulfilment = Fulfilment.Create(order.Id, null).Value!;
            fulfilment.MarkPicked(); fulfilment.MarkPacked(); fulfilment.Dispatch();
            var fl = FulfilmentLine.Create(fulfilment.Id, line.Id, qty).Value!;
            var delivery = Delivery.Create(fulfilment.Id, "OWN_RIDER", "TRK-S9").Value!;
            delivery.MarkInTransit();
            Orders.Seed(order); Lines.Seed(line); Fulfilments.Seed(fulfilment);
            FulfilmentLines.Seed(fl); Deliveries.Seed(delivery);
            return (order, line, fulfilment, delivery);
        }
    }

    [Fact]
    public void ChargeRule_FreeAboveThreshold_AndCodFee()
    {
        var rule = DeliveryChargeRule.Create("STD", 40, 499, 10, 0, 0).Value!;
        rule.Quote(132, null, true, false).Should().Be((40m, 10m));
        rule.Quote(600, null, true, false).Should().Be((0m, 10m));
        rule.Quote(600, null, false, false).Should().Be((0m, 0m));
    }

    [Fact]
    public async Task HomeDelivery_UnserviceablePincode_FailsClosed()
    {
        var w = new World();
        var (order, _, _, _) = w.SeedDispatched();
        // Back to a draft-shaped order for details: use a fresh draft.
        var draft = Order.Create("ORD-DRAFT-1", Guid.NewGuid(), null, null, StoreId,
            DateOnly.FromDateTime(DateTime.UtcNow), Guid.NewGuid().ToString()).Value!;
        w.Orders.Seed(draft);
        var slot = DeliverySlot.Create(StoreId, DateOnly.FromDateTime(DateTime.UtcNow),
            new TimeOnly(10, 0), new TimeOnly(12, 0), 5).Value!;
        w.Slots.Seed(slot);
        var rule = DeliveryChargeRule.Create("STD", 40, 499, 10, 0, 0).Value!;
        w.Rules.Seed(rule);
        var handler = new SetDeliveryDetailsCommandHandler(w.Orders, w.Lines, w.Areas,
            w.Slots, w.Rules, w.Uow);
        var result = await handler.Handle(new SetDeliveryDetailsCommand(draft.Id,
            new SetDeliveryDetailsRequest("HOME_DELIVERY", "COD", "STORE", "Babi",
                "9999999999", "Main Road", "Kolkata", "700001", null, null,
                slot.Id, rule.Id, null, false, null)), CancellationToken.None);
        result.IsFailure.Should().BeTrue();
        result.Error!.Message.Should().Contain("not serviceable");
        order.Should().NotBeNull();
    }

    [Fact]
    public async Task HomeDelivery_Serviceable_ChargeDerivedIntoTotal()
    {
        var w = new World();
        var draft = Order.Create("ORD-DRAFT-2", Guid.NewGuid(), null, null, StoreId,
            DateOnly.FromDateTime(DateTime.UtcNow), Guid.NewGuid().ToString()).Value!;
        var line = OrderLine.Create(draft.Id, SkuId, 2, 66, 5, "0401").Value!;
        draft.Recalculate(new[] { line });
        w.Orders.Seed(draft); w.Lines.Seed(line);
        w.Areas.Seed(ServiceableArea.Create("700001", StoreId, "Central").Value!);
        var slot = DeliverySlot.Create(StoreId, DateOnly.FromDateTime(DateTime.UtcNow),
            new TimeOnly(10, 0), new TimeOnly(12, 0), 5).Value!;
        w.Slots.Seed(slot);
        var rule = DeliveryChargeRule.Create("STD", 40, 499, 10, 0, 0).Value!;
        w.Rules.Seed(rule);
        var handler = new SetDeliveryDetailsCommandHandler(w.Orders, w.Lines, w.Areas,
            w.Slots, w.Rules, w.Uow);
        var result = await handler.Handle(new SetDeliveryDetailsCommand(draft.Id,
            new SetDeliveryDetailsRequest("HOME_DELIVERY", "COD", "STORE", "Babi",
                "9999999999", "Main Road", "Kolkata", "700001", null, null,
                slot.Id, rule.Id, null, false, null)), CancellationToken.None);
        result.IsSuccess.Should().BeTrue();
        result.Value!.DeliveryCharge.Should().Be(40);
        result.Value.CodFee.Should().Be(10);
        result.Value.TotalAmount.Should().Be(132 + 50);
    }

    [Fact]
    public async Task Invoice_GstBreakupDerived_SerialAllocated()
    {
        var w = new World();
        var (order, _, _, _) = w.SeedDispatched(qty: 2, price: 66, tax: 5);
        var handler = new GenerateOrderInvoiceCommandHandler(w.Orders, w.Lines,
            w.Invoices, w.InvoiceLines, w.Uow, w.Outbox, w.Tenant);
        var result = await handler.Handle(new GenerateOrderInvoiceCommand(order.Id),
            CancellationToken.None);
        result.IsSuccess.Should().BeTrue();
        result.Value!.GoodsTotal.Should().Be(132);
        result.Value.TaxableAmount.Should().Be(125.71m);
        (result.Value.CgstAmount + result.Value.SgstAmount).Should().Be(6.29m);
        result.Value.InvoiceNumber.Should().StartWith("ORD-INV/");
        w.Outbox.Written.Should().ContainSingle(e => e.EventType == nameof(OrderInvoiceIssued));
    }

    [Fact]
    public async Task Invoice_MissingTaxRate_FailsClosed()
    {
        var w = new World();
        var (order, _, _, _) = w.SeedDispatched(tax: null);
        var handler = new GenerateOrderInvoiceCommandHandler(w.Orders, w.Lines,
            w.Invoices, w.InvoiceLines, w.Uow, w.Outbox, w.Tenant);
        var result = await handler.Handle(new GenerateOrderInvoiceCommand(order.Id),
            CancellationToken.None);
        result.IsFailure.Should().BeTrue();
        result.Error!.Message.Should().Contain("silent 0%");
    }

    [Fact]
    public async Task Pod_WithoutEvidence_Rejected()
    {
        var w = new World();
        var (_, _, _, delivery) = w.SeedDispatched();
        var handler = new MarkDeliveryDeliveredCommandHandler(w.Deliveries,
            w.Fulfilments, w.Uow, w.Outbox, w.Tenant, w.Orders, w.Lines,
            w.FulfilmentLines, w.DeliveryLines, w.Invoices, w.Notifications, w.Actor);
        var result = await handler.Handle(new MarkDeliveryDeliveredCommand(delivery.Id,
            new PodRequest("Babi", null, null, null, null, null, null, null, null)),
            CancellationToken.None);
        result.IsFailure.Should().BeTrue();
        result.Error!.Message.Should().Contain("POD evidence");
    }

    [Fact]
    public async Task Pod_OtpVerified_DeliversAndMarksOrder()
    {
        var w = new World();
        var (order, _, _, delivery) = w.SeedDispatched();
        var otpHandler = new IssuePodOtpCommandHandler(w.Deliveries, w.Uow);
        var issued = await otpHandler.Handle(new IssuePodOtpCommand(delivery.Id),
            CancellationToken.None);
        issued.IsSuccess.Should().BeTrue();
        delivery.PodOtpHash.Should().NotBe(issued.Value!.Otp);
        var handler = new MarkDeliveryDeliveredCommandHandler(w.Deliveries,
            w.Fulfilments, w.Uow, w.Outbox, w.Tenant, w.Orders, w.Lines,
            w.FulfilmentLines, w.DeliveryLines, w.Invoices, w.Notifications, w.Actor);
        var result = await handler.Handle(new MarkDeliveryDeliveredCommand(delivery.Id,
            new PodRequest("Babi", issued.Value.Otp, null, null, null, null, null,
                "pod-key-1", null)), CancellationToken.None);
        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be("DELIVERED");
        order.Status.Should().Be("DELIVERED");
        // Offline replay with same key is a no-op success.
        var replay = await handler.Handle(new MarkDeliveryDeliveredCommand(delivery.Id,
            new PodRequest("Babi", null, null, "photo-ref", null, null, null,
                "pod-key-1", null)), CancellationToken.None);
        replay.IsSuccess.Should().BeTrue();
    }

    [Fact]
    public async Task PartialDelivery_RefusalBillsDeliveredOnly_AndEmitsStockLeg()
    {
        var w = new World();
        var (order, line, _, delivery) = w.SeedDispatched(qty: 2, price: 66, tax: 5);
        var handler = new MarkDeliveryDeliveredCommandHandler(w.Deliveries,
            w.Fulfilments, w.Uow, w.Outbox, w.Tenant, w.Orders, w.Lines,
            w.FulfilmentLines, w.DeliveryLines, w.Invoices, w.Notifications, w.Actor);
        var result = await handler.Handle(new MarkDeliveryDeliveredCommand(delivery.Id,
            new PodRequest("Babi", null, "sig-ref", null, null, null, null, null,
                new[] { new DeliveryLineRequest(line.Id, 1, 1, 0, "refused one") })),
            CancellationToken.None);
        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be("PARTIALLY_DELIVERED");
        order.Status.Should().Be("PARTIALLY_DELIVERED");
        line.QtyDelivered.Should().Be(1);
        line.QtyRefused.Should().Be(1);
        var evt = w.Outbox.Written
            .Single(e => e.EventType == nameof(OrderDeliveryPartiallyDelivered));
        var payload = (OrderDeliveryPartiallyDelivered)evt.Payload;
        payload.RefundAmount.Should().Be(66);
        payload.RefusedOrDamagedLines.Should().ContainSingle(l => l.Qty == 1);
        payload.StoreId.Should().Be(StoreId);
    }

    [Fact]
    public async Task FailedThenReattemptThenRto_EmitsStockLeg()
    {
        var w = new World();
        var (_, _, _, delivery) = w.SeedDispatched();
        var fail = new FailDeliveryCommandHandler(w.Deliveries, w.Fulfilments, w.Uow,
            w.Outbox, w.Tenant);
        (await fail.Handle(new FailDeliveryCommand(delivery.Id,
            new FailDeliveryRequest("Customer unavailable", DateTimeOffset.UtcNow.AddDays(1))),
            CancellationToken.None)).IsSuccess.Should().BeTrue();
        var outHandler = new MarkOutForDeliveryCommandHandler(w.Deliveries,
            w.Fulfilments, w.Orders, w.Notifications, w.Uow, w.Outbox, w.Tenant);
        var reattempt = await outHandler.Handle(
            new MarkOutForDeliveryCommand(delivery.Id), CancellationToken.None);
        reattempt.IsSuccess.Should().BeTrue();
        reattempt.Value!.AttemptCount.Should().Be(1);
        (await fail.Handle(new FailDeliveryCommand(delivery.Id,
            new FailDeliveryRequest("Refused at door", null)),
            CancellationToken.None)).IsSuccess.Should().BeTrue();
        var rto = new InitiateRtoCommandHandler(w.Deliveries, w.Uow);
        (await rto.Handle(new InitiateRtoCommand(delivery.Id,
            new RtoRequest("Two failed attempts")), CancellationToken.None))
            .IsSuccess.Should().BeTrue();
        var receive = new ReceiveRtoCommandHandler(w.Deliveries, w.Fulfilments,
            w.FulfilmentLines, w.Orders, w.Lines, w.Uow, w.Outbox, w.Tenant);
        var received = await receive.Handle(new ReceiveRtoCommand(delivery.Id),
            CancellationToken.None);
        received.IsSuccess.Should().BeTrue();
        received.Value!.Status.Should().Be("RTO_RECEIVED");
        var evt = w.Outbox.Written.Single(e => e.EventType == nameof(OrderDeliveryRtoReceived));
        ((OrderDeliveryRtoReceived)evt.Payload).Lines.Should().ContainSingle(l => l.Qty == 2);
    }

    [Fact]
    public async Task Cod_SettlementShortage_MakerChecker()
    {
        var w = new World();
        var (order, _, _, delivery) = w.SeedDispatched(paymentMode: "COD");
        var collection = CodCollection.Create(delivery.Id, order.Id, 182).Value!;
        w.Cod.Seed(collection);
        var record = new RecordCodCollectionCommandHandler(w.Cod, w.Uow, w.Outbox,
            w.Tenant, w.Actor);
        var recorded = await record.Handle(new RecordCodCollectionCommand(delivery.Id,
            new RecordCodCollectionRequest(182, "CASH", null)), CancellationToken.None);
        recorded.IsSuccess.Should().BeTrue();
        recorded.Value!.Status.Should().Be("COLLECTED");

        var create = new CreateCourierSettlementCommandHandler(w.Cod, w.Settlements,
            w.SettlementLines, w.Uow, w.Actor);
        var settlement = await create.Handle(new CreateCourierSettlementCommand(
            new CreateCourierSettlementRequest("OWN_RIDER", "REM-1", 150, 40,
                new[] { collection.Id })), CancellationToken.None);
        settlement.IsSuccess.Should().BeTrue();
        settlement.Value!.ExpectedAmount.Should().Be(182);
        settlement.Value.ShortageAmount.Should().Be(32);
        settlement.Value.Status.Should().Be("SHORTAGE");
        collection.Status.Should().Be("SETTLED");

        var approveSelf = new ApproveCourierSettlementCommandHandler(w.Settlements,
            w.Uow, w.Outbox, w.Tenant, w.Actor);
        (await approveSelf.Handle(new ApproveCourierSettlementCommand(settlement.Value.Id),
            CancellationToken.None)).IsFailure.Should().BeTrue();
        var approveOther = new ApproveCourierSettlementCommandHandler(w.Settlements,
            w.Uow, w.Outbox, w.Tenant, new FixedActorProvider(Guid.NewGuid()));
        (await approveOther.Handle(new ApproveCourierSettlementCommand(settlement.Value.Id),
            CancellationToken.None)).IsSuccess.Should().BeTrue();
    }

    [Fact]
    public async Task Close_WithoutInvoice_Blocked()
    {
        var w = new World();
        var (order, _, _, delivery) = w.SeedDispatched();
        var pod = new MarkDeliveryDeliveredCommandHandler(w.Deliveries, w.Fulfilments,
            w.Uow, w.Outbox, w.Tenant, w.Orders, w.Lines, w.FulfilmentLines,
            w.DeliveryLines, w.Invoices, w.Notifications, w.Actor);
        await pod.Handle(new MarkDeliveryDeliveredCommand(delivery.Id,
            new PodRequest("Babi", null, "sig", null, null, null, null, null, null)),
            CancellationToken.None);
        var close = new CloseOrderCommandHandler(w.Orders, w.Uow, w.Invoices, w.Cod);
        var result = await close.Handle(new CloseOrderCommand(order.Id), CancellationToken.None);
        result.IsFailure.Should().BeTrue();
        result.Error!.Message.Should().Contain("tax invoice");
    }

    [Fact]
    public async Task PartialAllocation_BackorderAndPromise()
    {
        var w = new World();
        var channel = Channel.Create("B2B", "Wholesale").Value!;
        w.Channels.Seed(channel);
        var order = Order.Create("ORD-ALLOC-1", channel.Id, null, null, StoreId,
            DateOnly.FromDateTime(DateTime.UtcNow), Guid.NewGuid().ToString()).Value!;
        var line = OrderLine.Create(order.Id, SkuId, 10, 165, 5, "0713").Value!;
        order.Recalculate(new[] { line });
        order.Confirm();
        w.Orders.Seed(order); w.Lines.Seed(line);
        var handler = new AllocatePartialOrderCommandHandler(w.Orders, w.Lines, w.Uow);
        var result = await handler.Handle(new AllocatePartialOrderCommand(order.Id,
            new AllocatePartialRequest(new[] { new AllocateLineRequest(line.Id, 4) },
                DateOnly.FromDateTime(DateTime.UtcNow.AddDays(3)))), CancellationToken.None);
        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be("PARTIALLY_ALLOCATED");
        line.QtyBackordered.Should().Be(6);
    }

    [Fact]
    public async Task ChannelImport_Idempotent_AndMappingQueue()
    {
        var w = new World();
        var channel = Channel.Create("OMS", "Marketplace").Value!;
        w.Channels.Seed(channel);
        var handler = new ImportChannelOrderCommandHandler(w.Imports, w.Channels,
            w.Orders, w.Lines, w.Uow);
        var request = new ChannelImportRequest(channel.Id, "EXT-1", "{}", false,
            "ORD-EXT-1", StoreId, "key-ext-1",
            new[] { new AddOrderLineRequest(SkuId, 1, 99, 18, "3306") });
        var first = await handler.Handle(new ImportChannelOrderCommand(request),
            CancellationToken.None);
        first.IsSuccess.Should().BeTrue();
        first.Value!.Status.Should().Be("IMPORTED");
        var replay = await handler.Handle(new ImportChannelOrderCommand(request),
            CancellationToken.None);
        replay.IsSuccess.Should().BeTrue();
        replay.Value!.Id.Should().Be(first.Value.Id);

        var mapping = await handler.Handle(new ImportChannelOrderCommand(
            request with { ExternalOrderId = "EXT-2", MappingRequired = true }),
            CancellationToken.None);
        mapping.Value!.Status.Should().Be("MAPPING_REQUIRED");
    }

    [Fact]
    public async Task Pickup_ExchangeNeedsDelivery_AndReceiptEmits()
    {
        var w = new World();
        var (order, _, _, delivery) = w.SeedDispatched();
        var create = new CreatePickupRequestCommandHandler(w.Pickups, w.Orders, w.Uow);
        var bad = await create.Handle(new CreatePickupRequestCommand(
            new CreatePickupRequestRequest(order.Id, null, null, "EXCHANGE", null,
                "Main Road", "9999999999", "OWN_RIDER")), CancellationToken.None);
        bad.IsFailure.Should().BeTrue();
        var good = await create.Handle(new CreatePickupRequestCommand(
            new CreatePickupRequestRequest(order.Id, null, delivery.Id, "EXCHANGE",
                null, "Main Road", "9999999999", "OWN_RIDER")), CancellationToken.None);
        good.IsSuccess.Should().BeTrue();
        var picked = new MarkPickupPickedUpCommandHandler(w.Pickups, w.Uow, w.Outbox, w.Tenant);
        (await picked.Handle(new MarkPickupPickedUpCommand(good.Value!.Id),
            CancellationToken.None)).IsSuccess.Should().BeTrue();
        w.Outbox.Written.Should().Contain(e => e.EventType == nameof(ReturnsPickupReceived));
    }

    [Fact]
    public void Slot_CapacityGuard()
    {
        var slot = DeliverySlot.Create(StoreId, DateOnly.FromDateTime(DateTime.UtcNow),
            new TimeOnly(10, 0), new TimeOnly(12, 0), 1).Value!;
        slot.Book().IsSuccess.Should().BeTrue();
        slot.Book().IsFailure.Should().BeTrue();
    }

    [Fact]
    public void ShortPick_ReasonRequired()
    {
        var line = FulfilmentLine.Create(Guid.NewGuid(), Guid.NewGuid(), 5).Value!;
        line.RecordPick(3, null).IsFailure.Should().BeTrue();
        line.RecordPick(3, "Damaged in bin").IsSuccess.Should().BeTrue();
        line.QtyShort.Should().Be(2);
    }
}
