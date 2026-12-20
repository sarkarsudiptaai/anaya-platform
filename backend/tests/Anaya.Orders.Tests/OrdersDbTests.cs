using Anaya.Orders.Application;
using Anaya.Orders.Application.Commands.B2bCustomers;
using Anaya.Orders.Application.Commands.Channels;
using Anaya.Orders.Application.Commands.CreditChecks;
using Anaya.Orders.Application.Commands.Deliveries;
using Anaya.Orders.Application.Commands.Fulfilments;
using Anaya.Orders.Application.Commands.Orders;
using Anaya.Orders.Domain;
using Anaya.Orders.Infrastructure;
using Anaya.Orders.Infrastructure.Repositories;
using Anaya.Shared.Kernel;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Anaya.Orders.Tests;

/// <summary>
/// Database-gated tests (skipped unless ORDERS_TEST_CONNECTION is set).
/// These prove what the in-memory handler tests cannot: the real EF
/// repositories round-trip through PostgreSQL, the DDL unique constraints
/// (channel code globally, order number, idempotency key) and foreign keys
/// are enforced by the database, the tenant query filter hides other
/// tenants' rows, and the real <c>EfInboxStore</c> records an event id
/// exactly once — the second recording returns false.
///
/// The schema is sql/09_orders.sql (10 tables, schema "orders"), run by
/// Babi — never by EF migrations. These tests assume it is already applied
/// to the database ORDERS_TEST_CONNECTION points at.
/// </summary>
public sealed class OrdersDbTests : IClassFixture<TestFixture>
{
    private readonly TestFixture _fixture;

    public OrdersDbTests(TestFixture fixture)
    {
        _fixture = fixture;
    }

    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.UtcNow);

    [RequiresPostgres]
    public async Task Channel_RoundTrips_ThroughRealRepositories_TenantStamped()
    {
        var code = "B2B-" + Guid.NewGuid().ToString("N")[..8];
        Guid channelId;

        using (var db = _fixture.CreateDbContext())
        {
            var tenant = new FixedTenantProvider(_fixture.TenantId);
            var handler = new CreateChannelCommandHandler(
                new ChannelRepository(db), db,
                new OutboxWriter(db, tenant), tenant);

            var result = await handler.Handle(
                new CreateChannelCommand(new CreateChannelRequest(code, "Wholesale")),
                CancellationToken.None);
            result.IsSuccess.Should().BeTrue();
            channelId = result.Value!.Id;
        }

        // A fresh context re-reads from the database: the row exists, the
        // tenant was stamped by SaveChangesAsync, and the outbox row is
        // PENDING with the real aggregate id.
        using (var db = _fixture.CreateDbContext())
        {
            var channel = await db.Channels.FirstOrDefaultAsync(c => c.Id == channelId);
            channel.Should().NotBeNull();
            channel!.TenantId.Should().Be(_fixture.TenantId);
            channel.Code.Should().Be(code);
            channel.Name.Should().Be("Wholesale");
            channel.Version.Should().Be(1);

            var outbox = await db.OutboxEvents
                .Where(e => e.AggregateId == channelId)
                .ToListAsync();
            outbox.Should().ContainSingle();
            outbox[0].EventType.Should().Be(nameof(Anaya.Shared.Contracts.ChannelCreated));
            outbox[0].Status.Should().Be("PENDING");
            outbox[0].TenantId.Should().Be(_fixture.TenantId);
        }
    }

    [RequiresPostgres]
    public async Task B2bCustomer_RoundTrips_ThroughRealRepositories_TenantStamped()
    {
        var code = "CUST-" + Guid.NewGuid().ToString("N")[..8];
        Guid customerId;

        using (var db = _fixture.CreateDbContext())
        {
            var tenant = new FixedTenantProvider(_fixture.TenantId);
            var handler = new CreateB2bCustomerCommandHandler(
                new B2bCustomerRepository(db), db,
                new OutboxWriter(db, tenant), tenant);

            var result = await handler.Handle(
                new CreateB2bCustomerCommand(new CreateB2bCustomerRequest(
                    code, "Acme Traders", "27AAAAA0000A1Z5", 100000m, "NET30")),
                CancellationToken.None);
            result.IsSuccess.Should().BeTrue();
            customerId = result.Value!.Id;
        }

        using (var db = _fixture.CreateDbContext())
        {
            var customer = await db.B2bCustomers.FirstOrDefaultAsync(c => c.Id == customerId);
            customer.Should().NotBeNull();
            customer!.TenantId.Should().Be(_fixture.TenantId);
            customer.Code.Should().Be(code);
            customer.Status.Should().Be(B2bCustomer.Active);
            customer.CreditLimit.Should().Be(100000m);
            customer.CreditUsed.Should().Be(0m);
            customer.Version.Should().Be(1);

            var outbox = await db.OutboxEvents
                .Where(e => e.AggregateId == customerId)
                .ToListAsync();
            outbox.Should().ContainSingle();
            outbox[0].EventType.Should().Be(nameof(Anaya.Shared.Contracts.B2bCustomerCreated));
            outbox[0].Status.Should().Be("PENDING");
        }
    }

    [RequiresPostgres]
    public async Task Order_FullFlow_RoundTrips_ChannelCustomerOrderCheckConfirmAllocateFulfilDeliver()
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        Guid orderId;
        Guid lineId;
        Guid fulfilmentId;
        Guid deliveryId;
        var skuId = Guid.NewGuid();

        using (var db = _fixture.CreateDbContext())
        {
            var tenant = new FixedTenantProvider(_fixture.TenantId);
            var outbox = new OutboxWriter(db, tenant);
            var channels = new ChannelRepository(db);
            var customers = new B2bCustomerRepository(db);
            var orders = new OrderRepository(db);
            var lines = new OrderLineRepository(db);
            var checks = new CreditCheckRepository(db);
            var fulfilments = new FulfilmentRepository(db);
            var fulfilmentLines = new FulfilmentLineRepository(db);
            var deliveries = new DeliveryRepository(db);

            var channel = await new CreateChannelCommandHandler(channels, db, outbox, tenant)
                .Handle(new CreateChannelCommand(new CreateChannelRequest("B2B-" + suffix, "Wholesale")),
                    CancellationToken.None);
            channel.IsSuccess.Should().BeTrue();

            var customer = await new CreateB2bCustomerCommandHandler(customers, db, outbox, tenant)
                .Handle(new CreateB2bCustomerCommand(new CreateB2bCustomerRequest(
                    "CUST-" + suffix, "Acme Traders", null, 100000m, null)),
                    CancellationToken.None);
            customer.IsSuccess.Should().BeTrue();

            var order = await new CreateOrderCommandHandler(orders, channels, customers, db)
                .Handle(new CreateOrderCommand(new CreateOrderRequest(
                    "ORD-" + suffix, channel.Value!.Id, customer.Value!.Id, null,
                    Guid.NewGuid(),
                    Today, "key-" + suffix)),
                    CancellationToken.None);
            order.IsSuccess.Should().BeTrue();
            orderId = order.Value!.Id;
            order.Value.Status.Should().Be(Order.Draft);
            order.Value.TotalAmount.Should().Be(0m);

            var line = await new AddOrderLineCommandHandler(orders, lines, db)
                .Handle(new AddOrderLineCommand(orderId,
                    new AddOrderLineRequest(skuId, 2m, 100m, 18m, "0401")),
                    CancellationToken.None);
            line.IsSuccess.Should().BeTrue();
            lineId = line.Value!.Id;
            line.Value.LineTotal.Should().Be(200m);

            var check = await new RunCreditCheckCommandHandler(orders, customers, checks, db, outbox, tenant)
                .Handle(new RunCreditCheckCommand(new RunCreditCheckRequest(orderId, null)),
                    CancellationToken.None);
            check.IsSuccess.Should().BeTrue();
            check.Value!.Result.Should().Be(CreditCheck.Approved);

            var confirmed = await new ConfirmOrderCommandHandler(orders, lines, customers, checks, db, outbox, tenant)
                .Handle(new ConfirmOrderCommand(orderId), CancellationToken.None);
            confirmed.IsSuccess.Should().BeTrue();
            confirmed.Value!.Status.Should().Be(Order.Confirmed);

            var allocated = await new AllocateOrderCommandHandler(orders, lines, db)
                .Handle(new AllocateOrderCommand(orderId), CancellationToken.None);
            allocated.IsSuccess.Should().BeTrue();

            var fulfilment = await new CreateFulfilmentCommandHandler(fulfilments, orders, db)
                .Handle(new CreateFulfilmentCommand(new CreateFulfilmentRequest(orderId, null)),
                    CancellationToken.None);
            fulfilment.IsSuccess.Should().BeTrue();
            fulfilmentId = fulfilment.Value!.Id;

            var fulfilmentLine = await new AddFulfilmentLineCommandHandler(fulfilments, fulfilmentLines, lines, db)
                .Handle(new AddFulfilmentLineCommand(fulfilmentId,
                    new AddFulfilmentLineRequest(lineId, 2m)),
                    CancellationToken.None);
            fulfilmentLine.IsSuccess.Should().BeTrue();

            var picked = await new MarkFulfilmentPickedCommandHandler(fulfilments, fulfilmentLines, db)
                .Handle(new MarkFulfilmentPickedCommand(fulfilmentId), CancellationToken.None);
            picked.IsSuccess.Should().BeTrue();

            var packed = await new MarkFulfilmentPackedCommandHandler(fulfilments, db)
                .Handle(new MarkFulfilmentPackedCommand(fulfilmentId), CancellationToken.None);
            packed.IsSuccess.Should().BeTrue();

            var dispatched = await new DispatchFulfilmentCommandHandler(fulfilments, fulfilmentLines, lines, db, outbox, tenant)
                .Handle(new DispatchFulfilmentCommand(fulfilmentId), CancellationToken.None);
            dispatched.IsSuccess.Should().BeTrue();
            dispatched.Value!.Status.Should().Be(Fulfilment.Dispatched);

            var delivery = await new CreateDeliveryCommandHandler(deliveries, fulfilments, db)
                .Handle(new CreateDeliveryCommand(new CreateDeliveryRequest(fulfilmentId, "Delhivery", "TRK-" + suffix)),
                    CancellationToken.None);
            delivery.IsSuccess.Should().BeTrue();
            deliveryId = delivery.Value!.Id;

            var inTransit = await new MarkDeliveryInTransitCommandHandler(deliveries, db)
                .Handle(new MarkDeliveryInTransitCommand(deliveryId), CancellationToken.None);
            inTransit.IsSuccess.Should().BeTrue();

            var delivered = await new MarkDeliveryDeliveredCommandHandler(deliveries, fulfilments, db, outbox, tenant)
                .Handle(new MarkDeliveryDeliveredCommand(deliveryId, new PodRequest("Receiver", null, "sig-ref", null, null, null, null, null, null)), CancellationToken.None);
            delivered.IsSuccess.Should().BeTrue();

            var orderDelivered = await new MarkOrderDeliveredCommandHandler(orders, db)
                .Handle(new MarkOrderDeliveredCommand(orderId), CancellationToken.None);
            orderDelivered.IsSuccess.Should().BeTrue();

            var invoice = await new Anaya.Orders.Application.Commands.DeliveryCycle.GenerateOrderInvoiceCommandHandler(
                    orders, lines, new Anaya.Orders.Infrastructure.Repositories.OrderInvoiceRepository(db),
                    new Anaya.Orders.Infrastructure.Repositories.OrderInvoiceLineRepository(db),
                    db, outbox, tenant)
                .Handle(new Anaya.Orders.Application.Commands.DeliveryCycle.GenerateOrderInvoiceCommand(orderId),
                    CancellationToken.None);
            invoice.IsSuccess.Should().BeTrue();

            var closed = await new CloseOrderCommandHandler(orders, db,
                    new Anaya.Orders.Infrastructure.Repositories.OrderInvoiceRepository(db))
                .Handle(new CloseOrderCommand(orderId), CancellationToken.None);
            closed.IsSuccess.Should().BeTrue();
            closed.Value!.Status.Should().Be(Order.Closed);
        }

        // A fresh context re-reads the final states from the database.
        using (var db = _fixture.CreateDbContext())
        {
            var order = await db.Orders.FirstOrDefaultAsync(o => o.Id == orderId);
            order.Should().NotBeNull();
            order!.Status.Should().Be(Order.Closed);
            order.TotalAmount.Should().Be(200m);
            order.TenantId.Should().Be(_fixture.TenantId);

            var line = await db.OrderLines.FirstOrDefaultAsync(l => l.Id == lineId);
            line.Should().NotBeNull();
            line!.QtyOrdered.Should().Be(2m);
            line.QtyAllocated.Should().Be(2m);
            line.QtyFulfilled.Should().Be(2m);

            var fulfilment = await db.Fulfilments.FirstOrDefaultAsync(f => f.Id == fulfilmentId);
            fulfilment.Should().NotBeNull();
            fulfilment!.Status.Should().Be(Fulfilment.Delivered);
            fulfilment.ShippedAt.Should().NotBeNull();

            var delivery = await db.Deliveries.FirstOrDefaultAsync(d => d.Id == deliveryId);
            delivery.Should().NotBeNull();
            delivery!.Status.Should().Be(Delivery.Delivered);
            delivery.DeliveredAt.Should().NotBeNull();
            delivery.TrackingNumber.Should().Be("TRK-" + suffix);

            var customer = await db.B2bCustomers.FirstOrDefaultAsync(c => c.Code == "CUST-" + suffix);
            customer.Should().NotBeNull();
            customer!.CreditUsed.Should().Be(200m);

            var outboxRows = await db.OutboxEvents
                .Where(e => e.TenantId == _fixture.TenantId)
                .ToListAsync();
            outboxRows.Should().Contain(e => e.EventType == "ChannelCreated");
            outboxRows.Should().Contain(e => e.EventType == "B2bCustomerCreated");
            outboxRows.Should().Contain(e => e.EventType == "OrderCreditChecked");
            outboxRows.Should().Contain(e => e.EventType == "OrderConfirmed");
            outboxRows.Should().Contain(e => e.EventType == "OrderFulfilmentDispatched");
            outboxRows.Should().Contain(e => e.EventType == "OrderDelivered");
            outboxRows.Should().OnlyContain(e => e.Status == "PENDING");
        }
    }

    [RequiresPostgres]
    public async Task UniqueConstraints_Enforced_ChannelCode_OrderNumber_IdempotencyKey()
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];

        // Channel code is globally unique per the DDL.
        using (var db = _fixture.CreateDbContext())
        {
            db.Channels.Add(Channel.Create("B2B-" + suffix, "Wholesale").Value!);
            await db.SaveChangesAsync();
        }

        using (var db = _fixture.CreateDbContext())
        {
            db.Channels.Add(Channel.Create("B2B-" + suffix, "Wholesale again").Value!);
            Func<Task> act = async () => await db.SaveChangesAsync();
            await act.Should().ThrowAsync<DbUpdateException>();
        }

        // Order number and idempotency key are both unique.
        Guid channelId;
        using (var db = _fixture.CreateDbContext())
        {
            var channel = Channel.Create("POS-" + suffix, "Retail").Value!;
            db.Channels.Add(channel);
            await db.SaveChangesAsync();
            channelId = channel.Id;
        }

        using (var db = _fixture.CreateDbContext())
        {
            db.Orders.Add(Order.Create("ORD-" + suffix, channelId, null, null, null,
                Today, "key-" + suffix).Value!);
            await db.SaveChangesAsync();
        }

        using (var db = _fixture.CreateDbContext())
        {
            db.Orders.Add(Order.Create("ORD-" + suffix, channelId, null, null, null,
                Today, "key-" + suffix + "-other").Value!);
            Func<Task> act = async () => await db.SaveChangesAsync();
            await act.Should().ThrowAsync<DbUpdateException>();
        }

        using (var db = _fixture.CreateDbContext())
        {
            db.Orders.Add(Order.Create("ORD-" + suffix + "-OTHER", channelId, null, null, null,
                Today, "key-" + suffix).Value!);
            Func<Task> act = async () => await db.SaveChangesAsync();
            await act.Should().ThrowAsync<DbUpdateException>();
        }
    }

    [RequiresPostgres]
    public async Task ForeignKeys_Enforced_OrderNeedsChannel_LineNeedsOrder()
    {
        Guid channelId;
        using (var db = _fixture.CreateDbContext())
        {
            var channel = Channel.Create("POS-" + Guid.NewGuid().ToString("N")[..8], "Retail").Value!;
            db.Channels.Add(channel);
            await db.SaveChangesAsync();
            channelId = channel.Id;
        }

        // An order pointing at a channel that does not exist.
        using (var db = _fixture.CreateDbContext())
        {
            db.Orders.Add(Order.Create("ORD-" + Guid.NewGuid().ToString("N")[..8],
                Guid.NewGuid(), null, null, null, Today, "key-x").Value!);
            Func<Task> act = async () => await db.SaveChangesAsync();
            await act.Should().ThrowAsync<DbUpdateException>();
        }

        // An order line pointing at an order that does not exist.
        using (var db = _fixture.CreateDbContext())
        {
            db.OrderLines.Add(OrderLine.Create(Guid.NewGuid(), Guid.NewGuid(), 1m, 100m).Value!);
            Func<Task> act = async () => await db.SaveChangesAsync();
            await act.Should().ThrowAsync<DbUpdateException>();
        }

        // A fulfilment line pointing at a fulfilment that does not exist.
        using (var db = _fixture.CreateDbContext())
        {
            db.FulfilmentLines.Add(FulfilmentLine.Create(Guid.NewGuid(), Guid.NewGuid(), 1m).Value!);
            Func<Task> act = async () => await db.SaveChangesAsync();
            await act.Should().ThrowAsync<DbUpdateException>();
        }
    }

    [RequiresPostgres]
    public async Task TenantFilter_HidesOtherTenantsRows()
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var otherTenantId = Guid.NewGuid();

        using (var db = _fixture.CreateDbContext())
        {
            var channel = Channel.Create("B2B-" + suffix, "Wholesale").Value!;
            db.Channels.Add(channel);
            await db.SaveChangesAsync();

            var order = Order.Create("ORD-" + suffix, channel.Id, null, null, null,
                Today, "key-" + suffix).Value!;
            db.Orders.Add(order);
            await db.SaveChangesAsync();
        }

        // This tenant's context sees both rows.
        using (var db = _fixture.CreateDbContext())
        {
            var channels = await db.Channels.ToListAsync();
            channels.Should().Contain(c => c.Code == "B2B-" + suffix);
            var orders = await db.Orders.ToListAsync();
            orders.Should().Contain(o => o.OrderNumber == "ORD-" + suffix);
        }

        // Another tenant's context must not see this tenant's rows.
        using (var otherDb = _fixture.CreateDbContext(otherTenantId))
        {
            var channels = await otherDb.Channels.ToListAsync();
            channels.Should().BeEmpty();
            var orders = await otherDb.Orders.ToListAsync();
            orders.Should().BeEmpty();
        }
    }

    [RequiresPostgres]
    public async Task EfInboxStore_RecordsExactlyOnce()
    {
        using (var db = _fixture.CreateDbContext())
        {
            var inbox = new EfInboxStore(db);
            var eventId = "OrderConfirmed:" + Guid.NewGuid().ToString("N");

            var first = await inbox.TryRecordAsync(eventId, _fixture.TenantId);
            first.Should().BeTrue();

            var second = await inbox.TryRecordAsync(eventId, _fixture.TenantId);
            second.Should().BeFalse();

            await db.SaveChangesAsync();

            var rows = await db.InboxEvents
                .IgnoreQueryFilters()
                .Where(e => e.EventId == eventId)
                .ToListAsync();
            rows.Should().ContainSingle();
            rows[0].Status.Should().Be("PROCESSED");
            rows[0].TenantId.Should().Be(_fixture.TenantId);
        }
    }
}
