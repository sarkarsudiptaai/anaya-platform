using System.Linq.Expressions;
using Anaya.Orders.Application;
using Anaya.Orders.Application.Commands.B2bCustomers;
using Anaya.Orders.Application.Commands.Channels;
using Anaya.Orders.Application.Commands.CreditChecks;
using Anaya.Orders.Application.Commands.Deliveries;
using Anaya.Orders.Application.Commands.Fulfilments;
using Anaya.Orders.Application.Commands.Orders;
using Anaya.Orders.Application.Queries.B2bCustomers;
using Anaya.Orders.Application.Queries.Channels;
using Anaya.Orders.Application.Queries.CreditChecks;
using Anaya.Orders.Application.Queries.Deliveries;
using Anaya.Orders.Application.Queries.Fulfilments;
using Anaya.Orders.Application.Queries.Orders;
using Anaya.Orders.Application.Repositories;
using Anaya.Orders.Domain;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentAssertions;
using Xunit;

namespace Anaya.Orders.Tests;

/// <summary>
/// Handler tests for the Orders service, against hand-written in-memory fake
/// repositories — no Moq, no database. The ValidationBehavior pipeline is
/// NOT exercised here (see ValidatorTests); these tests prove handler logic:
/// the channel/customer masters and their delete guards, the order lifecycle
/// (DRAFT → CONFIRMED → ALLOCATED → PICKED → PACKED → DISPATCHED →
/// DELIVERED → CLOSED, CANCELLED from DRAFT/CONFIRMED/ALLOCATED), the B2B
/// credit gate (ATP-13: APPROVED check + ACTIVE customer before confirm,
/// credit reserved on confirm and released on cancel), idempotency replay,
/// fulfilment pick/pack/dispatch with the over-fulfilment guard, delivery
/// completion marking the fulfilment delivered, and that every outbox write
/// forwards the entity's real id (the Catalog v1 Guid.Empty bug must not
/// recur).
///
/// VERIFIED handler surface (read from Anaya.Orders.Application on
/// 2026-12-04 — commands wrap *Request records; handlers take aggregate
/// repository interfaces, never DbSets; Orders owns the order and the
/// fulfilment — it never touches stock quantities directly; the stock
/// reservation and the fulfilment consumption are Inventory API calls the
/// handlers make, driven by the OrderConfirmed / OrderCancelled /
/// OrderFulfilmentDispatched events carrying the lines):
///   Commands (32): Create/Update/DeleteChannel; Create/Update/Block/
///     Unblock/DeleteB2bCustomer; CreateOrder, Add/RemoveOrderLine,
///     Confirm/Allocate/Cancel/CloseOrder, MarkOrderPicked/Packed/
///     Dispatched/Delivered; RunCreditCheck; CreateFulfilment,
///     Add/RemoveFulfilmentLine, MarkFulfilmentPicked/Packed, Dispatch/
///     MarkDelivered/CancelFulfilment; CreateDelivery, MarkDelivery
///     InTransit/Delivered/Failed.
///   Queries (14): Get/ListChannel(s); Get/ListB2bCustomer(s); Get/List
///     Order(s), ListOrderLines; Get/ListCreditCheck(s); Get/List
///     Fulfilment(s), ListFulfilmentLines; Get/ListDelivery(ies).
///   Consumers (0): Orders publishes only — it listens to no other
///     service's events. IInboxStore exists only because Infrastructure's
///     EfInboxStore implements it (the Warehouse lesson); the DB tests
///     still prove it records exactly once.
///   Outbox events (7, Shared.Contracts): ChannelCreated (aggregate
///     "Channel"), B2bCustomerCreated (aggregate "B2bCustomer"),
///     OrderCreditChecked (aggregate "CreditCheck"), OrderConfirmed
///     (aggregate "Order"), OrderCancelled (aggregate "Order"),
///     OrderFulfilmentDispatched (aggregate "Fulfilment"),
///     OrderDelivered (aggregate "Delivery"). DRAFT creation of an order,
///     fulfilment or delivery emits nothing; allocation, the order
///     pick/pack/dispatch/deliver marks, the fulfilment pick/pack marks,
///     updates, deletes and cancellations of fulfilments emit nothing
///     either. (OrderCancelled IS emitted on cancel, so Inventory can
///     release the reservation.)
///   One in-memory-only caveat, documented where it bites: the fake unit
///     of work has no transaction, so a handler that mutates entities and
///     then fails leaves the mutations in memory. The one place that bites
///     is MarkDeliveryDelivered: it marks the delivery DELIVERED before
///     looking up its fulfilment, so a missing fulfilment leaves the
///     delivery delivered in memory (in production the whole SaveChanges
///     rolls back). A test must NOT assert delivery state after a failed
///     mark-delivered — it asserts the failure result instead.
///   A second in-memory difference, handled by the fakes (see
///     <see cref="InMemoryRepository{T}"/>): EF Core queries do not see
///     entities added but not yet saved, and AddOrderLine relies on that —
///     it adds the line, lists the order's lines, then adds the new line
///     to the list before recalculating. A naive fake (Add immediately
///     visible) would double-count the new line. The fake therefore stages
///     added entities until SaveChangesAsync, exactly like EF.
///   Credit-check ordering: ConfirmOrder picks the latest check by
///     CheckedAt, then Id. The domain stamps CheckedAt with UtcNow, so
///     tests that seed two checks sleep 2ms between them to make the
///     ordering deterministic instead of relying on clock ticks.
/// </summary>
public sealed class HandlerTests
{
    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.UtcNow);

    // ------------------------------------------------------------------
    // Channels.
    // ------------------------------------------------------------------

    [Fact]
    public async Task CreateChannel_Succeeds_EmitsChannelCreated_WithRealId()
    {
        var world = new World();

        var result = await world.CreateChannelHandler().Handle(
            new CreateChannelCommand(new CreateChannelRequest("B2B", "Wholesale")),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Code.Should().Be("B2B");
        result.Value.Name.Should().Be("Wholesale");
        world.Outbox.Written.Should().ContainSingle();
        var (aggregateType, aggregateId, eventType, payload) = world.Outbox.Written[0];
        aggregateType.Should().Be("Channel");
        aggregateId.Should().Be(result.Value.Id);
        aggregateId.Should().NotBe(Guid.Empty);
        eventType.Should().Be(nameof(ChannelCreated));
        var evt = (ChannelCreated)payload;
        evt.ChannelId.Should().Be(result.Value.Id);
        evt.Code.Should().Be("B2B");
        evt.Name.Should().Be("Wholesale");
        evt.TenantId.Should().Be(world.TenantId);
        world.Uow.SaveChangesCalls.Should().Be(1);
    }

    [Fact]
    public async Task CreateChannel_DuplicateCode_ReturnsConflict()
    {
        var world = new World();
        world.SeedChannel("B2B");

        var duplicate = await world.CreateChannelHandler().Handle(
            new CreateChannelCommand(new CreateChannelRequest("B2B", "Wholesale again")),
            CancellationToken.None);

        duplicate.IsFailure.Should().BeTrue();
        duplicate.Error!.Code.Should().Be("conflict");
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task UpdateChannel_Succeeds_RenamesOnly()
    {
        var world = new World();
        var channel = world.SeedChannel("B2B");

        var result = await world.UpdateChannelHandler().Handle(
            new UpdateChannelCommand(channel.Id, new UpdateChannelRequest("Wholesale (B2B)")),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Name.Should().Be("Wholesale (B2B)");
        result.Value.Code.Should().Be("B2B");
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task UpdateChannel_UnknownId_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.UpdateChannelHandler().Handle(
            new UpdateChannelCommand(Guid.NewGuid(), new UpdateChannelRequest("Wholesale")),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task DeleteChannel_Succeeds_WhenUnused()
    {
        var world = new World();
        var channel = world.SeedChannel("B2B");

        var result = await world.DeleteChannelHandler().Handle(
            new DeleteChannelCommand(channel.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        world.Channels.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task DeleteChannel_UnknownId_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.DeleteChannelHandler().Handle(
            new DeleteChannelCommand(Guid.NewGuid()), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task DeleteChannel_WithOrders_ReturnsConflict()
    {
        var world = new World();
        var channel = world.SeedChannel("B2B");
        world.SeedOrder(channel.Id);

        var result = await world.DeleteChannelHandler().Handle(
            new DeleteChannelCommand(channel.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("conflict");
        world.Channels.Items.Should().ContainSingle();
    }

    // ------------------------------------------------------------------
    // B2B customers.
    // ------------------------------------------------------------------

    [Fact]
    public async Task CreateB2bCustomer_Succeeds_EmitsB2bCustomerCreated_WithRealId()
    {
        var world = new World();

        var result = await world.CreateB2bCustomerHandler().Handle(
            new CreateB2bCustomerCommand(new CreateB2bCustomerRequest(
                "CUST-1", "Acme Traders", "27AAAAA0000A1Z5", 100000m, "NET30")),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Code.Should().Be("CUST-1");
        result.Value.Status.Should().Be(B2bCustomer.Active);
        result.Value.CreditUsed.Should().Be(0m);
        result.Value.CreditLimit.Should().Be(100000m);
        world.Outbox.Written.Should().ContainSingle();
        var (aggregateType, aggregateId, eventType, payload) = world.Outbox.Written[0];
        aggregateType.Should().Be("B2bCustomer");
        aggregateId.Should().Be(result.Value.Id);
        aggregateId.Should().NotBe(Guid.Empty);
        eventType.Should().Be(nameof(B2bCustomerCreated));
        var evt = (B2bCustomerCreated)payload;
        evt.B2bCustomerId.Should().Be(result.Value.Id);
        evt.Name.Should().Be("Acme Traders");
        evt.CreditLimit.Should().Be(100000m);
        world.Uow.SaveChangesCalls.Should().Be(1);
    }

    [Fact]
    public async Task CreateB2bCustomer_DuplicateCode_ReturnsConflict()
    {
        var world = new World();
        world.SeedCustomer("CUST-1");

        var duplicate = await world.CreateB2bCustomerHandler().Handle(
            new CreateB2bCustomerCommand(new CreateB2bCustomerRequest(
                "CUST-1", "Acme Traders again", null, 100000m, null)),
            CancellationToken.None);

        duplicate.IsFailure.Should().BeTrue();
        duplicate.Error!.Code.Should().Be("conflict");
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task UpdateB2bCustomer_Succeeds()
    {
        var world = new World();
        var customer = world.SeedCustomer("CUST-1", 100000m);

        var result = await world.UpdateB2bCustomerHandler().Handle(
            new UpdateB2bCustomerCommand(customer.Id, new UpdateB2bCustomerRequest(
                "Acme Traders Pvt Ltd", "27AAAAA0000A1Z5", 200000m, "NET45")),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.LegalName.Should().Be("Acme Traders Pvt Ltd");
        result.Value.CreditLimit.Should().Be(200000m);
        result.Value.Code.Should().Be("CUST-1");
    }

    [Fact]
    public async Task UpdateB2bCustomer_UnknownId_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.UpdateB2bCustomerHandler().Handle(
            new UpdateB2bCustomerCommand(Guid.NewGuid(), new UpdateB2bCustomerRequest(
                "Acme Traders", null, 100000m, null)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task UpdateB2bCustomer_LimitBelowUsed_ReturnsValidation()
    {
        var world = new World();
        var customer = world.SeedCustomer("CUST-1", 100000m);
        customer.ReserveCredit(60000m);

        var result = await world.UpdateB2bCustomerHandler().Handle(
            new UpdateB2bCustomerCommand(customer.Id, new UpdateB2bCustomerRequest(
                "Acme Traders", null, 50000m, null)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        customer.CreditLimit.Should().Be(100000m);
    }

    [Fact]
    public async Task BlockAndUnblockB2bCustomer_RoundTrip()
    {
        var world = new World();
        var customer = world.SeedCustomer("CUST-1");

        var blocked = await world.BlockB2bCustomerHandler().Handle(
            new BlockB2bCustomerCommand(customer.Id), CancellationToken.None);
        blocked.IsSuccess.Should().BeTrue();
        blocked.Value!.Status.Should().Be(B2bCustomer.Blocked);

        var blockedAgain = await world.BlockB2bCustomerHandler().Handle(
            new BlockB2bCustomerCommand(customer.Id), CancellationToken.None);
        blockedAgain.IsFailure.Should().BeTrue();
        blockedAgain.Error!.Code.Should().Be("validation");

        var unblocked = await world.UnblockB2bCustomerHandler().Handle(
            new UnblockB2bCustomerCommand(customer.Id), CancellationToken.None);
        unblocked.IsSuccess.Should().BeTrue();
        unblocked.Value!.Status.Should().Be(B2bCustomer.Active);

        var unblockedAgain = await world.UnblockB2bCustomerHandler().Handle(
            new UnblockB2bCustomerCommand(customer.Id), CancellationToken.None);
        unblockedAgain.IsFailure.Should().BeTrue();
        unblockedAgain.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task BlockB2bCustomer_UnknownId_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.BlockB2bCustomerHandler().Handle(
            new BlockB2bCustomerCommand(Guid.NewGuid()), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task DeleteB2bCustomer_Succeeds_WhenUnused()
    {
        var world = new World();
        var customer = world.SeedCustomer("CUST-1");

        var result = await world.DeleteB2bCustomerHandler().Handle(
            new DeleteB2bCustomerCommand(customer.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        world.Customers.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task DeleteB2bCustomer_WithOrders_ReturnsConflict()
    {
        var world = new World();
        var channel = world.SeedChannel("B2B");
        var customer = world.SeedCustomer("CUST-1");
        world.SeedOrder(channel.Id, customer.Id);

        var result = await world.DeleteB2bCustomerHandler().Handle(
            new DeleteB2bCustomerCommand(customer.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("conflict");
    }

    [Fact]
    public async Task DeleteB2bCustomer_WithCreditCheckOnly_ReturnsConflict()
    {
        var world = new World();
        var channel = world.SeedChannel("B2B");
        var customer = world.SeedCustomer("CUST-1");
        var order = world.SeedOrder(channel.Id, customer.Id);
        world.SeedCreditCheck(customer.Id, order.Id, 100m, CreditCheck.Approved);
        // No order references the customer after the order is removed from
        // the fake — the credit check alone must still block the delete.
        world.Orders.Remove(order);

        var result = await world.DeleteB2bCustomerHandler().Handle(
            new DeleteB2bCustomerCommand(customer.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("conflict");
    }

    [Fact]
    public async Task DeleteB2bCustomer_UnknownId_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.DeleteB2bCustomerHandler().Handle(
            new DeleteB2bCustomerCommand(Guid.NewGuid()), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    // ------------------------------------------------------------------
    // Orders: create + lines.
    // ------------------------------------------------------------------

    [Fact]
    public async Task CreateOrder_Succeeds_DraftWithZeroTotal_NoOutbox()
    {
        var world = new World();
        var channel = world.SeedChannel("POS");

        var result = await world.CreateOrderHandler().Handle(
            new CreateOrderCommand(new CreateOrderRequest(
                "ORD-1001", channel.Id, null, Guid.NewGuid(), null, Today, "key-1")),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(Order.Draft);
        result.Value.TotalAmount.Should().Be(0m);
        result.Value.OrderNumber.Should().Be("ORD-1001");
        world.Outbox.Written.Should().BeEmpty();
        world.Uow.SaveChangesCalls.Should().Be(1);
    }

    [Fact]
    public async Task CreateOrder_UnknownChannel_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.CreateOrderHandler().Handle(
            new CreateOrderCommand(new CreateOrderRequest(
                "ORD-1001", Guid.NewGuid(), null, null, null, Today, "key-1")),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task CreateOrder_UnknownB2bCustomer_ReturnsNotFound()
    {
        var world = new World();
        var channel = world.SeedChannel("B2B");

        var result = await world.CreateOrderHandler().Handle(
            new CreateOrderCommand(new CreateOrderRequest(
                "ORD-1001", channel.Id, Guid.NewGuid(), null, null, Today, "key-1")),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task CreateOrder_DuplicateOrderNumber_ReturnsConflict()
    {
        var world = new World();
        var channel = world.SeedChannel("POS");
        world.SeedOrder(channel.Id, number: "ORD-1001");

        var duplicate = await world.CreateOrderHandler().Handle(
            new CreateOrderCommand(new CreateOrderRequest(
                "ORD-1001", channel.Id, null, null, null, Today, "key-other")),
            CancellationToken.None);

        duplicate.IsFailure.Should().BeTrue();
        duplicate.Error!.Code.Should().Be("conflict");
    }

    [Fact]
    public async Task CreateOrder_IdempotencyReplay_ReturnsOriginal()
    {
        var world = new World();
        var channel = world.SeedChannel("POS");

        var first = await world.CreateOrderHandler().Handle(
            new CreateOrderCommand(new CreateOrderRequest(
                "ORD-1001", channel.Id, null, null, null, Today, "key-1")),
            CancellationToken.None);
        first.IsSuccess.Should().BeTrue();

        // Same key, different order number: the original is returned.
        var replay = await world.CreateOrderHandler().Handle(
            new CreateOrderCommand(new CreateOrderRequest(
                "ORD-1001-OTHER", channel.Id, null, null, null, Today, "key-1")),
            CancellationToken.None);

        replay.IsSuccess.Should().BeTrue();
        replay.Value!.Id.Should().Be(first.Value!.Id);
        replay.Value.OrderNumber.Should().Be("ORD-1001");
        world.Orders.Items.Should().ContainSingle();
    }

    [Fact]
    public async Task AddOrderLine_Succeeds_ReDerivesTotal()
    {
        var world = new World();
        var channel = world.SeedChannel("POS");
        var order = world.SeedOrder(channel.Id);

        var line1 = await world.AddOrderLineHandler().Handle(
            new AddOrderLineCommand(order.Id, new AddOrderLineRequest(Guid.NewGuid(), 2m, 100m)),
            CancellationToken.None);
        line1.IsSuccess.Should().BeTrue();
        line1.Value!.LineTotal.Should().Be(200m);

        var line2 = await world.AddOrderLineHandler().Handle(
            new AddOrderLineCommand(order.Id, new AddOrderLineRequest(Guid.NewGuid(), 3m, 50m)),
            CancellationToken.None);
        line2.IsSuccess.Should().BeTrue();

        // The total is the sum of the lines — the staged line is counted
        // exactly once (the fake stages adds until SaveChanges, like EF).
        world.Orders.Items.Single(o => o.Id == order.Id).TotalAmount.Should().Be(350m);
    }

    [Fact]
    public async Task AddOrderLine_NonDraftOrder_ReturnsValidation()
    {
        var world = new World();
        var channel = world.SeedChannel("POS");
        var order = world.SeedOrder(channel.Id);
        order.Confirm();

        var result = await world.AddOrderLineHandler().Handle(
            new AddOrderLineCommand(order.Id, new AddOrderLineRequest(Guid.NewGuid(), 1m, 100m)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task AddOrderLine_UnknownOrder_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.AddOrderLineHandler().Handle(
            new AddOrderLineCommand(Guid.NewGuid(), new AddOrderLineRequest(Guid.NewGuid(), 1m, 100m)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task RemoveOrderLine_Succeeds_ReDerivesTotal()
    {
        var world = new World();
        var channel = world.SeedChannel("POS");
        var order = world.SeedOrder(channel.Id);
        var line1 = world.SeedOrderLine(order.Id, 2m, 100m);
        var line2 = world.SeedOrderLine(order.Id, 3m, 50m);
        world.RecalculateOrder(order.Id);

        var result = await world.RemoveOrderLineHandler().Handle(
            new RemoveOrderLineCommand(order.Id, line1.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        world.Orders.Items.Single(o => o.Id == order.Id).TotalAmount.Should().Be(150m);
        world.Lines.Items.Should().ContainSingle(l => l.Id == line2.Id);
    }

    [Fact]
    public async Task RemoveOrderLine_LineOfAnotherOrder_ReturnsNotFound()
    {
        var world = new World();
        var channel = world.SeedChannel("POS");
        var order1 = world.SeedOrder(channel.Id, number: "ORD-1");
        var order2 = world.SeedOrder(channel.Id, number: "ORD-2");
        var line = world.SeedOrderLine(order2.Id, 1m, 100m);

        var result = await world.RemoveOrderLineHandler().Handle(
            new RemoveOrderLineCommand(order1.Id, line.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task RemoveOrderLine_NonDraftOrder_ReturnsValidation()
    {
        var world = new World();
        var channel = world.SeedChannel("POS");
        var order = world.SeedOrder(channel.Id);
        var line = world.SeedOrderLine(order.Id, 1m, 100m);
        order.Confirm();

        var result = await world.RemoveOrderLineHandler().Handle(
            new RemoveOrderLineCommand(order.Id, line.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    // ------------------------------------------------------------------
    // Orders: confirm + the credit gate.
    // ------------------------------------------------------------------

    [Fact]
    public async Task ConfirmRetailOrder_Succeeds_EmitsOrderConfirmed_WithLines()
    {
        var world = new World();
        var channel = world.SeedChannel("POS");
        var order = world.SeedOrder(channel.Id);
        var skuId = Guid.NewGuid();
        world.SeedOrderLine(order.Id, 2m, 100m, skuId);
        world.RecalculateOrder(order.Id);

        var result = await world.ConfirmOrderHandler().Handle(
            new ConfirmOrderCommand(order.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(Order.Confirmed);
        result.Value.TotalAmount.Should().Be(200m);
        world.Outbox.Written.Should().ContainSingle();
        var (aggregateType, aggregateId, eventType, payload) = world.Outbox.Written[0];
        aggregateType.Should().Be("Order");
        aggregateId.Should().Be(order.Id);
        eventType.Should().Be(nameof(OrderConfirmed));
        var evt = (OrderConfirmed)payload;
        evt.OrderId.Should().Be(order.Id);
        evt.OrderNumber.Should().Be(order.OrderNumber);
        evt.ChannelId.Should().Be(channel.Id);
        evt.StoreId.Should().Be(world.StoreId);
        evt.B2bCustomerId.Should().BeNull();
        evt.TotalAmount.Should().Be(200m);
        evt.Lines.Should().ContainSingle(l => l.SkuId == skuId && l.Qty == 2m);
        evt.TenantId.Should().Be(world.TenantId);
    }

    [Fact]
    public async Task ConfirmOrder_WithoutFulfillingStore_ReturnsValidation_StaysDraft()
    {
        // Integration pass §4(a): Inventory reserves against the fulfilling
        // store on OrderConfirmed, so confirm refuses a store-less order
        // instead of emitting an event Inventory would have to guess at.
        var world = new World();
        var channel = world.SeedChannel("POS");
        var order = world.SeedOrderWithoutStore(channel.Id);
        world.SeedOrderLine(order.Id, 2m, 100m);
        world.RecalculateOrder(order.Id);

        var result = await world.ConfirmOrderHandler().Handle(
            new ConfirmOrderCommand(order.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        result.Error.Message.Should().Contain("fulfilling store required");
        order.Status.Should().Be(Order.Draft);
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task ConfirmOrder_UnknownId_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.ConfirmOrderHandler().Handle(
            new ConfirmOrderCommand(Guid.NewGuid()), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task ConfirmOrder_NonDraft_ReturnsValidation()
    {
        var world = new World();
        var channel = world.SeedChannel("POS");
        var order = world.SeedOrder(channel.Id);
        order.Confirm();

        var result = await world.ConfirmOrderHandler().Handle(
            new ConfirmOrderCommand(order.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task ConfirmB2bOrder_NoCreditCheck_ReturnsValidation()
    {
        var world = new World();
        var channel = world.SeedChannel("B2B");
        var customer = world.SeedCustomer("CUST-1", 100000m);
        var order = world.SeedOrder(channel.Id, customer.Id);

        var result = await world.ConfirmOrderHandler().Handle(
            new ConfirmOrderCommand(order.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        order.Status.Should().Be(Order.Draft);
    }

    [Fact]
    public async Task ConfirmB2bOrder_BlockedCheck_ReturnsValidation()
    {
        var world = new World();
        var channel = world.SeedChannel("B2B");
        var customer = world.SeedCustomer("CUST-1", 100000m);
        var order = world.SeedOrder(channel.Id, customer.Id);
        world.SeedOrderLine(order.Id, 2m, 100m);
        world.RecalculateOrder(order.Id);
        world.SeedCreditCheck(customer.Id, order.Id, 200m, CreditCheck.Blocked);

        var result = await world.ConfirmOrderHandler().Handle(
            new ConfirmOrderCommand(order.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        order.Status.Should().Be(Order.Draft);
        customer.CreditUsed.Should().Be(0m);
    }

    [Fact]
    public async Task ConfirmB2bOrder_ApprovedCheck_ReservesCredit()
    {
        var world = new World();
        var channel = world.SeedChannel("B2B");
        var customer = world.SeedCustomer("CUST-1", 100000m);
        var order = world.SeedOrder(channel.Id, customer.Id);
        world.SeedOrderLine(order.Id, 2m, 100m);
        world.RecalculateOrder(order.Id);
        world.SeedCreditCheck(customer.Id, order.Id, 200m, CreditCheck.Approved);

        var result = await world.ConfirmOrderHandler().Handle(
            new ConfirmOrderCommand(order.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(Order.Confirmed);
        customer.CreditUsed.Should().Be(200m);
        var evt = (OrderConfirmed)world.Outbox.Written.Single().Payload;
        evt.B2bCustomerId.Should().Be(customer.Id);
        evt.TotalAmount.Should().Be(200m);
    }

    [Fact]
    public async Task ConfirmB2bOrder_BlockedCustomer_ReturnsValidation_EvenWithApprovedCheck()
    {
        var world = new World();
        var channel = world.SeedChannel("B2B");
        var customer = world.SeedCustomer("CUST-1", 100000m);
        var order = world.SeedOrder(channel.Id, customer.Id);
        world.SeedCreditCheck(customer.Id, order.Id, 100m, CreditCheck.Approved);
        customer.Block();

        var result = await world.ConfirmOrderHandler().Handle(
            new ConfirmOrderCommand(order.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        order.Status.Should().Be(Order.Draft);
    }

    [Fact]
    public async Task ConfirmB2bOrder_LatestCheckWins_BlockedThenApproved()
    {
        var world = new World();
        var channel = world.SeedChannel("B2B");
        var customer = world.SeedCustomer("CUST-1", 100000m);
        var order = world.SeedOrder(channel.Id, customer.Id);
        world.SeedOrderLine(order.Id, 2m, 100m);
        world.RecalculateOrder(order.Id);
        world.SeedCreditCheck(customer.Id, order.Id, 200m, CreditCheck.Blocked);
        await Task.Delay(2);
        world.SeedCreditCheck(customer.Id, order.Id, 200m, CreditCheck.Approved);

        var result = await world.ConfirmOrderHandler().Handle(
            new ConfirmOrderCommand(order.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(Order.Confirmed);
    }

    [Fact]
    public async Task ConfirmB2bOrder_LatestCheckWins_ApprovedThenBlocked()
    {
        var world = new World();
        var channel = world.SeedChannel("B2B");
        var customer = world.SeedCustomer("CUST-1", 100000m);
        var order = world.SeedOrder(channel.Id, customer.Id);
        world.SeedCreditCheck(customer.Id, order.Id, 100m, CreditCheck.Approved);
        await Task.Delay(2);
        world.SeedCreditCheck(customer.Id, order.Id, 100m, CreditCheck.Blocked);

        var result = await world.ConfirmOrderHandler().Handle(
            new ConfirmOrderCommand(order.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        order.Status.Should().Be(Order.Draft);
    }

    [Fact]
    public async Task ConfirmB2bOrder_SecondOrderAfterFirstReserves_ReturnsValidation()
    {
        // Both checks run while the limit is free, so both approve; the
        // second confirm then finds the credit already reserved — the
        // race window the ReserveCredit call closes.
        var world = new World();
        var channel = world.SeedChannel("B2B");
        var customer = world.SeedCustomer("CUST-1", 100000m);
        var order1 = world.SeedOrder(channel.Id, customer.Id, number: "ORD-1");
        var order2 = world.SeedOrder(channel.Id, customer.Id, number: "ORD-2");
        world.SeedOrderLine(order1.Id, 1m, 60000m);
        world.RecalculateOrder(order1.Id);
        world.SeedOrderLine(order2.Id, 1m, 60000m);
        world.RecalculateOrder(order2.Id);
        world.SeedCreditCheck(customer.Id, order1.Id, 60000m, CreditCheck.Approved);
        world.SeedCreditCheck(customer.Id, order2.Id, 60000m, CreditCheck.Approved);

        var first = await world.ConfirmOrderHandler().Handle(
            new ConfirmOrderCommand(order1.Id), CancellationToken.None);
        first.IsSuccess.Should().BeTrue();
        customer.CreditUsed.Should().Be(60000m);

        var second = await world.ConfirmOrderHandler().Handle(
            new ConfirmOrderCommand(order2.Id), CancellationToken.None);
        second.IsFailure.Should().BeTrue();
        second.Error!.Code.Should().Be("validation");
        order2.Status.Should().Be(Order.Draft);
    }

    // ------------------------------------------------------------------
    // Orders: allocate / cancel / close / marks.
    // ------------------------------------------------------------------

    [Fact]
    public async Task AllocateOrder_Succeeds_AllocatesEveryLine()
    {
        var world = new World();
        var order = await world.SeedConfirmedRetailOrderAsync(2m, 100m);
        var line = world.Lines.Items.Single(l => l.OrderId == order.Id);

        var result = await world.AllocateOrderHandler().Handle(
            new AllocateOrderCommand(order.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(Order.Allocated);
        line.QtyAllocated.Should().Be(2m);
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task AllocateOrder_DraftOrder_ReturnsValidation()
    {
        var world = new World();
        var channel = world.SeedChannel("POS");
        var order = world.SeedOrder(channel.Id);

        var result = await world.AllocateOrderHandler().Handle(
            new AllocateOrderCommand(order.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task AllocateOrder_NoLines_ReturnsValidation()
    {
        var world = new World();
        var channel = world.SeedChannel("POS");
        var order = world.SeedOrder(channel.Id);
        order.Confirm();

        var result = await world.AllocateOrderHandler().Handle(
            new AllocateOrderCommand(order.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        order.Status.Should().Be(Order.Confirmed);
    }

    [Fact]
    public async Task AllocateOrder_UnknownId_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.AllocateOrderHandler().Handle(
            new AllocateOrderCommand(Guid.NewGuid()), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task CancelDraftOrder_Succeeds_EmitsOrderCancelled()
    {
        var world = new World();
        var channel = world.SeedChannel("POS");
        var order = world.SeedOrder(channel.Id);
        var skuId = Guid.NewGuid();
        world.SeedOrderLine(order.Id, 2m, 100m, skuId);
        world.RecalculateOrder(order.Id);

        var result = await world.CancelOrderHandler().Handle(
            new CancelOrderCommand(order.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(Order.Cancelled);
        world.Outbox.Written.Should().ContainSingle();
        var (aggregateType, aggregateId, eventType, payload) = world.Outbox.Written[0];
        aggregateType.Should().Be("Order");
        aggregateId.Should().Be(order.Id);
        eventType.Should().Be(nameof(OrderCancelled));
        var evt = (OrderCancelled)payload;
        evt.OrderId.Should().Be(order.Id);
        evt.OrderNumber.Should().Be(order.OrderNumber);
        evt.B2bCustomerId.Should().BeNull();
        evt.WasConfirmed.Should().BeFalse(); // draft: no reservation to release
        evt.Lines.Should().ContainSingle(l => l.SkuId == skuId && l.Qty == 2m);
    }

    [Fact]
    public async Task CancelConfirmedB2bOrder_ReleasesCredit_EmitsOrderCancelled()
    {
        var world = new World();
        var order = await world.SeedConfirmedB2bOrderAsync(2m, 100m, limit: 100000m);
        var customer = world.Customers.Items.Single();
        customer.CreditUsed.Should().Be(200m);
        world.Outbox.Written.Clear();

        var result = await world.CancelOrderHandler().Handle(
            new CancelOrderCommand(order.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(Order.Cancelled);
        customer.CreditUsed.Should().Be(0m);
        var evt = (OrderCancelled)world.Outbox.Written.Single().Payload;
        evt.B2bCustomerId.Should().Be(customer.Id);
        evt.WasConfirmed.Should().BeTrue(); // Inventory must release the hold
    }

    [Fact]
    public async Task CancelAllocatedOrder_Succeeds()
    {
        var world = new World();
        var order = await world.SeedAllocatedOrderAsync();
        world.Outbox.Written.Clear();

        var result = await world.CancelOrderHandler().Handle(
            new CancelOrderCommand(order.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(Order.Cancelled);
        world.Outbox.Written.Should().ContainSingle();
    }

    [Fact]
    public async Task CancelPickedOrder_ReturnsValidation()
    {
        var world = new World();
        var order = await world.SeedAllocatedOrderAsync();
        await world.MarkOrderPickedHandler().Handle(
            new MarkOrderPickedCommand(order.Id), CancellationToken.None);

        var result = await world.CancelOrderHandler().Handle(
            new CancelOrderCommand(order.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        order.Status.Should().Be(Order.Picked);
    }

    [Fact]
    public async Task CancelOrder_UnknownId_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.CancelOrderHandler().Handle(
            new CancelOrderCommand(Guid.NewGuid()), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task OrderLifecycle_Marks_DriveDraftToClosed()
    {
        var world = new World();
        var order = await world.SeedDispatchedOrderAsync();

        var delivered = await world.MarkOrderDeliveredHandler().Handle(
            new MarkOrderDeliveredCommand(order.Id), CancellationToken.None);
        delivered.IsSuccess.Should().BeTrue();
        delivered.Value!.Status.Should().Be(Order.Delivered);

        var closed = await world.CloseOrderHandler().Handle(
            new CloseOrderCommand(order.Id), CancellationToken.None);
        closed.IsSuccess.Should().BeTrue();
        closed.Value!.Status.Should().Be(Order.Closed);
    }

    [Fact]
    public async Task MarkOrderPicked_FromConfirmed_ReturnsValidation()
    {
        var world = new World();
        var order = await world.SeedConfirmedRetailOrderAsync(1m, 100m);

        var result = await world.MarkOrderPickedHandler().Handle(
            new MarkOrderPickedCommand(order.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task MarkOrderPacked_FromAllocated_ReturnsValidation()
    {
        var world = new World();
        var order = await world.SeedAllocatedOrderAsync();

        var result = await world.MarkOrderPackedHandler().Handle(
            new MarkOrderPackedCommand(order.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task MarkOrderDispatched_FromPicked_ReturnsValidation()
    {
        var world = new World();
        var order = await world.SeedAllocatedOrderAsync();
        await world.MarkOrderPickedHandler().Handle(
            new MarkOrderPickedCommand(order.Id), CancellationToken.None);

        var result = await world.MarkOrderDispatchedHandler().Handle(
            new MarkOrderDispatchedCommand(order.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task MarkOrderDelivered_FromPacked_ReturnsValidation()
    {
        var world = new World();
        var order = await world.SeedAllocatedOrderAsync();
        await world.MarkOrderPickedHandler().Handle(
            new MarkOrderPickedCommand(order.Id), CancellationToken.None);
        await world.MarkOrderPackedHandler().Handle(
            new MarkOrderPackedCommand(order.Id), CancellationToken.None);

        var result = await world.MarkOrderDeliveredHandler().Handle(
            new MarkOrderDeliveredCommand(order.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task CloseOrder_FromDispatched_ReturnsValidation()
    {
        var world = new World();
        var order = await world.SeedDispatchedOrderAsync();

        var result = await world.CloseOrderHandler().Handle(
            new CloseOrderCommand(order.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task MarkOrderPicked_UnknownId_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.MarkOrderPickedHandler().Handle(
            new MarkOrderPickedCommand(Guid.NewGuid()), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    // ------------------------------------------------------------------
    // Credit checks.
    // ------------------------------------------------------------------

    [Fact]
    public async Task RunCreditCheck_Approved_WhenWithinLimit_EmitsOrderCreditChecked()
    {
        var world = new World();
        var channel = world.SeedChannel("B2B");
        var customer = world.SeedCustomer("CUST-1", 100000m);
        var order = world.SeedOrder(channel.Id, customer.Id);
        world.SeedOrderLine(order.Id, 2m, 100m);
        world.RecalculateOrder(order.Id);

        var result = await world.RunCreditCheckHandler().Handle(
            new RunCreditCheckCommand(new RunCreditCheckRequest(order.Id, null)),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Result.Should().Be(CreditCheck.Approved);
        result.Value.RequestedAmount.Should().Be(200m);
        result.Value.B2bCustomerId.Should().Be(customer.Id);
        result.Value.OrderId.Should().Be(order.Id);
        world.Outbox.Written.Should().ContainSingle();
        var (aggregateType, aggregateId, eventType, payload) = world.Outbox.Written[0];
        aggregateType.Should().Be("CreditCheck");
        aggregateId.Should().Be(result.Value.Id);
        eventType.Should().Be(nameof(OrderCreditChecked));
        var evt = (OrderCreditChecked)payload;
        evt.OrderId.Should().Be(order.Id);
        evt.B2bCustomerId.Should().Be(customer.Id);
        evt.RequestedAmount.Should().Be(200m);
        evt.Result.Should().Be(CreditCheck.Approved);
    }

    [Fact]
    public async Task RunCreditCheck_ExplicitAmount_UsesIt()
    {
        var world = new World();
        var channel = world.SeedChannel("B2B");
        var customer = world.SeedCustomer("CUST-1", 100000m);
        var order = world.SeedOrder(channel.Id, customer.Id);
        world.SeedOrderLine(order.Id, 1m, 100m);
        world.RecalculateOrder(order.Id);

        var result = await world.RunCreditCheckHandler().Handle(
            new RunCreditCheckCommand(new RunCreditCheckRequest(order.Id, 90000m)),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Result.Should().Be(CreditCheck.Approved);
        result.Value.RequestedAmount.Should().Be(90000m);
    }

    [Fact]
    public async Task RunCreditCheck_OverLimit_IsBlocked()
    {
        var world = new World();
        var channel = world.SeedChannel("B2B");
        var customer = world.SeedCustomer("CUST-1", 100000m);
        var order = world.SeedOrder(channel.Id, customer.Id);
        world.SeedOrderLine(order.Id, 1m, 100001m);
        world.RecalculateOrder(order.Id);

        var result = await world.RunCreditCheckHandler().Handle(
            new RunCreditCheckCommand(new RunCreditCheckRequest(order.Id, null)),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Result.Should().Be(CreditCheck.Blocked);
        world.Outbox.Written.Should().ContainSingle();
    }

    [Fact]
    public async Task RunCreditCheck_BlockedCustomer_IsBlocked()
    {
        var world = new World();
        var channel = world.SeedChannel("B2B");
        var customer = world.SeedCustomer("CUST-1", 100000m);
        var order = world.SeedOrder(channel.Id, customer.Id);
        customer.Block();

        var result = await world.RunCreditCheckHandler().Handle(
            new RunCreditCheckCommand(new RunCreditCheckRequest(order.Id, null)),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Result.Should().Be(CreditCheck.Blocked);
    }

    [Fact]
    public async Task RunCreditCheck_UsedCreditCountsAgainstLimit()
    {
        var world = new World();
        var channel = world.SeedChannel("B2B");
        var customer = world.SeedCustomer("CUST-1", 100000m);
        customer.ReserveCredit(90000m);
        var order = world.SeedOrder(channel.Id, customer.Id);
        world.SeedOrderLine(order.Id, 1m, 20000m);
        world.RecalculateOrder(order.Id);

        var result = await world.RunCreditCheckHandler().Handle(
            new RunCreditCheckCommand(new RunCreditCheckRequest(order.Id, null)),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Result.Should().Be(CreditCheck.Blocked);
    }

    [Fact]
    public async Task RunCreditCheck_NonB2bOrder_ReturnsValidation()
    {
        var world = new World();
        var channel = world.SeedChannel("POS");
        var order = world.SeedOrder(channel.Id);

        var result = await world.RunCreditCheckHandler().Handle(
            new RunCreditCheckCommand(new RunCreditCheckRequest(order.Id, null)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task RunCreditCheck_NonDraftOrder_ReturnsValidation()
    {
        var world = new World();
        var order = await world.SeedConfirmedRetailOrderAsync(1m, 100m);

        var result = await world.RunCreditCheckHandler().Handle(
            new RunCreditCheckCommand(new RunCreditCheckRequest(order.Id, null)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task RunCreditCheck_UnknownOrder_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.RunCreditCheckHandler().Handle(
            new RunCreditCheckCommand(new RunCreditCheckRequest(Guid.NewGuid(), null)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task RunCreditCheck_AgainAfterBlocked_IsAllowedWhileDraft()
    {
        var world = new World();
        var channel = world.SeedChannel("B2B");
        var customer = world.SeedCustomer("CUST-1", 100000m);
        var order = world.SeedOrder(channel.Id, customer.Id);
        world.SeedOrderLine(order.Id, 1m, 200000m);
        world.RecalculateOrder(order.Id);

        var blocked = await world.RunCreditCheckHandler().Handle(
            new RunCreditCheckCommand(new RunCreditCheckRequest(order.Id, null)),
            CancellationToken.None);
        blocked.IsSuccess.Should().BeTrue();
        blocked.Value!.Result.Should().Be(CreditCheck.Blocked);

        // The limit is raised (for example the customer paid); re-running
        // the check while the order is still DRAFT approves it.
        customer.Update("Acme Traders", null, 300000m, null);

        var approved = await world.RunCreditCheckHandler().Handle(
            new RunCreditCheckCommand(new RunCreditCheckRequest(order.Id, null)),
            CancellationToken.None);
        approved.IsSuccess.Should().BeTrue();
        approved.Value!.Result.Should().Be(CreditCheck.Approved);
        world.Checks.Items.Should().HaveCount(2);
    }

    // ------------------------------------------------------------------
    // Fulfilments.
    // ------------------------------------------------------------------

    [Fact]
    public async Task CreateFulfilment_Succeeds_ForConfirmedOrder_NoOutbox()
    {
        var world = new World();
        var order = await world.SeedConfirmedRetailOrderAsync(1m, 100m);

        var result = await world.CreateFulfilmentHandler().Handle(
            new CreateFulfilmentCommand(new CreateFulfilmentRequest(order.Id, Guid.NewGuid())),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(Fulfilment.Draft);
        result.Value.OrderId.Should().Be(order.Id);
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task CreateFulfilment_ForDraftOrder_ReturnsValidation()
    {
        var world = new World();
        var channel = world.SeedChannel("POS");
        var order = world.SeedOrder(channel.Id);

        var result = await world.CreateFulfilmentHandler().Handle(
            new CreateFulfilmentCommand(new CreateFulfilmentRequest(order.Id, null)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task CreateFulfilment_UnknownOrder_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.CreateFulfilmentHandler().Handle(
            new CreateFulfilmentCommand(new CreateFulfilmentRequest(Guid.NewGuid(), null)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task AddFulfilmentLine_Succeeds()
    {
        var world = new World();
        var order = await world.SeedAllocatedOrderAsync();
        var orderLine = world.Lines.Items.Single(l => l.OrderId == order.Id);
        var fulfilment = world.SeedFulfilment(order.Id);

        var result = await world.AddFulfilmentLineHandler().Handle(
            new AddFulfilmentLineCommand(fulfilment.Id,
                new AddFulfilmentLineRequest(orderLine.Id, 2m)),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.FulfilmentId.Should().Be(fulfilment.Id);
        result.Value.OrderLineId.Should().Be(orderLine.Id);
        result.Value.Qty.Should().Be(2m);
    }

    [Fact]
    public async Task AddFulfilmentLine_OrderLineOfAnotherOrder_ReturnsNotFound()
    {
        var world = new World();
        var order1 = await world.SeedAllocatedOrderAsync();
        var order2 = await world.SeedAllocatedOrderAsync(number: "ORD-2");
        var otherLine = world.Lines.Items.Single(l => l.OrderId == order2.Id);
        var fulfilment = world.SeedFulfilment(order1.Id);

        var result = await world.AddFulfilmentLineHandler().Handle(
            new AddFulfilmentLineCommand(fulfilment.Id,
                new AddFulfilmentLineRequest(otherLine.Id, 1m)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task AddFulfilmentLine_NonDraftFulfilment_ReturnsValidation()
    {
        var world = new World();
        var order = await world.SeedAllocatedOrderAsync();
        var orderLine = world.Lines.Items.Single(l => l.OrderId == order.Id);
        var fulfilment = world.SeedFulfilment(order.Id);
        world.SeedFulfilmentLine(fulfilment.Id, orderLine.Id, 2m);
        await world.MarkFulfilmentPickedHandler().Handle(
            new MarkFulfilmentPickedCommand(fulfilment.Id), CancellationToken.None);

        var result = await world.AddFulfilmentLineHandler().Handle(
            new AddFulfilmentLineCommand(fulfilment.Id,
                new AddFulfilmentLineRequest(orderLine.Id, 1m)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task RemoveFulfilmentLine_Succeeds()
    {
        var world = new World();
        var order = await world.SeedAllocatedOrderAsync();
        var orderLine = world.Lines.Items.Single(l => l.OrderId == order.Id);
        var fulfilment = world.SeedFulfilment(order.Id);
        var line = world.SeedFulfilmentLine(fulfilment.Id, orderLine.Id, 2m);

        var result = await world.RemoveFulfilmentLineHandler().Handle(
            new RemoveFulfilmentLineCommand(fulfilment.Id, line.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        world.FulfilmentLines.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task RemoveFulfilmentLine_WrongFulfilment_ReturnsNotFound()
    {
        var world = new World();
        var order = await world.SeedAllocatedOrderAsync();
        var orderLine = world.Lines.Items.Single(l => l.OrderId == order.Id);
        var fulfilment1 = world.SeedFulfilment(order.Id);
        var fulfilment2 = world.SeedFulfilment(order.Id);
        var line = world.SeedFulfilmentLine(fulfilment1.Id, orderLine.Id, 2m);

        var result = await world.RemoveFulfilmentLineHandler().Handle(
            new RemoveFulfilmentLineCommand(fulfilment2.Id, line.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task MarkFulfilmentPicked_WithoutLines_ReturnsValidation()
    {
        var world = new World();
        var order = await world.SeedAllocatedOrderAsync();
        var fulfilment = world.SeedFulfilment(order.Id);

        var result = await world.MarkFulfilmentPickedHandler().Handle(
            new MarkFulfilmentPickedCommand(fulfilment.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        fulfilment.Status.Should().Be(Fulfilment.Draft);
    }

    [Fact]
    public async Task MarkFulfilmentPicked_WithLines_Succeeds()
    {
        var world = new World();
        var order = await world.SeedAllocatedOrderAsync();
        var orderLine = world.Lines.Items.Single(l => l.OrderId == order.Id);
        var fulfilment = world.SeedFulfilment(order.Id);
        world.SeedFulfilmentLine(fulfilment.Id, orderLine.Id, 2m);

        var result = await world.MarkFulfilmentPickedHandler().Handle(
            new MarkFulfilmentPickedCommand(fulfilment.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(Fulfilment.Picked);
    }

    [Fact]
    public async Task MarkFulfilmentPacked_FromDraft_ReturnsValidation()
    {
        var world = new World();
        var order = await world.SeedAllocatedOrderAsync();
        var fulfilment = world.SeedFulfilment(order.Id);

        var result = await world.MarkFulfilmentPackedHandler().Handle(
            new MarkFulfilmentPackedCommand(fulfilment.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task DispatchFulfilment_Succeeds_MovesLinesToFulfilled_EmitsEvent()
    {
        var world = new World();
        var order = await world.SeedAllocatedOrderAsync();
        var orderLine = world.Lines.Items.Single(l => l.OrderId == order.Id);
        var warehouseId = Guid.NewGuid();
        var fulfilment = world.SeedFulfilment(order.Id, warehouseId);
        world.SeedFulfilmentLine(fulfilment.Id, orderLine.Id, 2m);
        await world.MarkFulfilmentPickedHandler().Handle(
            new MarkFulfilmentPickedCommand(fulfilment.Id), CancellationToken.None);
        await world.MarkFulfilmentPackedHandler().Handle(
            new MarkFulfilmentPackedCommand(fulfilment.Id), CancellationToken.None);
        world.Outbox.Written.Clear();

        var result = await world.DispatchFulfilmentHandler().Handle(
            new DispatchFulfilmentCommand(fulfilment.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(Fulfilment.Dispatched);
        result.Value.ShippedAt.Should().NotBeNull();
        orderLine.QtyFulfilled.Should().Be(2m);
        world.Outbox.Written.Should().ContainSingle();
        var (aggregateType, aggregateId, eventType, payload) = world.Outbox.Written[0];
        aggregateType.Should().Be("Fulfilment");
        aggregateId.Should().Be(fulfilment.Id);
        eventType.Should().Be(nameof(OrderFulfilmentDispatched));
        var evt = (OrderFulfilmentDispatched)payload;
        evt.FulfilmentId.Should().Be(fulfilment.Id);
        evt.OrderId.Should().Be(order.Id);
        evt.WarehouseId.Should().Be(warehouseId);
        evt.Lines.Should().ContainSingle(l => l.SkuId == orderLine.SkuId && l.Qty == 2m);
    }

    [Fact]
    public async Task DispatchFulfilment_WithoutLines_ReturnsValidation()
    {
        var world = new World();
        var order = await world.SeedAllocatedOrderAsync();
        var fulfilment = world.SeedFulfilment(order.Id);
        fulfilment.MarkPicked();
        fulfilment.MarkPacked();

        var result = await world.DispatchFulfilmentHandler().Handle(
            new DispatchFulfilmentCommand(fulfilment.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task DispatchFulfilment_NotPacked_ReturnsValidation()
    {
        var world = new World();
        var order = await world.SeedAllocatedOrderAsync();
        var orderLine = world.Lines.Items.Single(l => l.OrderId == order.Id);
        var fulfilment = world.SeedFulfilment(order.Id);
        world.SeedFulfilmentLine(fulfilment.Id, orderLine.Id, 2m);

        var result = await world.DispatchFulfilmentHandler().Handle(
            new DispatchFulfilmentCommand(fulfilment.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task DispatchFulfilment_SplitAcrossTwoFulfilments_Succeeds()
    {
        // One order line of 5, split 3 + 2 across two fulfilments: both
        // dispatch, the line ends fully fulfilled.
        var world = new World();
        var order = await world.SeedAllocatedOrderAsync(qty: 5m, unitPrice: 100m);
        var orderLine = world.Lines.Items.Single(l => l.OrderId == order.Id);

        var fulfilment1 = world.SeedFulfilment(order.Id);
        world.SeedFulfilmentLine(fulfilment1.Id, orderLine.Id, 3m);
        await world.MarkFulfilmentPickedHandler().Handle(
            new MarkFulfilmentPickedCommand(fulfilment1.Id), CancellationToken.None);
        await world.MarkFulfilmentPackedHandler().Handle(
            new MarkFulfilmentPackedCommand(fulfilment1.Id), CancellationToken.None);
        var first = await world.DispatchFulfilmentHandler().Handle(
            new DispatchFulfilmentCommand(fulfilment1.Id), CancellationToken.None);
        first.IsSuccess.Should().BeTrue();
        orderLine.QtyFulfilled.Should().Be(3m);

        var fulfilment2 = world.SeedFulfilment(order.Id);
        world.SeedFulfilmentLine(fulfilment2.Id, orderLine.Id, 2m);
        await world.MarkFulfilmentPickedHandler().Handle(
            new MarkFulfilmentPickedCommand(fulfilment2.Id), CancellationToken.None);
        await world.MarkFulfilmentPackedHandler().Handle(
            new MarkFulfilmentPackedCommand(fulfilment2.Id), CancellationToken.None);
        var second = await world.DispatchFulfilmentHandler().Handle(
            new DispatchFulfilmentCommand(fulfilment2.Id), CancellationToken.None);
        second.IsSuccess.Should().BeTrue();
        orderLine.QtyFulfilled.Should().Be(5m);
    }

    [Fact]
    public async Task DispatchFulfilment_OverFulfilment_ReturnsValidation()
    {
        // One order line of 5: a first fulfilment of 3 dispatches, a
        // second of 3 would take the total to 6 — the guard refuses it.
        var world = new World();
        var order = await world.SeedAllocatedOrderAsync(qty: 5m, unitPrice: 100m);
        var orderLine = world.Lines.Items.Single(l => l.OrderId == order.Id);

        var fulfilment1 = world.SeedFulfilment(order.Id);
        world.SeedFulfilmentLine(fulfilment1.Id, orderLine.Id, 3m);
        await world.MarkFulfilmentPickedHandler().Handle(
            new MarkFulfilmentPickedCommand(fulfilment1.Id), CancellationToken.None);
        await world.MarkFulfilmentPackedHandler().Handle(
            new MarkFulfilmentPackedCommand(fulfilment1.Id), CancellationToken.None);
        var first = await world.DispatchFulfilmentHandler().Handle(
            new DispatchFulfilmentCommand(fulfilment1.Id), CancellationToken.None);
        first.IsSuccess.Should().BeTrue();

        var fulfilment2 = world.SeedFulfilment(order.Id);
        world.SeedFulfilmentLine(fulfilment2.Id, orderLine.Id, 3m);
        await world.MarkFulfilmentPickedHandler().Handle(
            new MarkFulfilmentPickedCommand(fulfilment2.Id), CancellationToken.None);
        await world.MarkFulfilmentPackedHandler().Handle(
            new MarkFulfilmentPackedCommand(fulfilment2.Id), CancellationToken.None);
        var second = await world.DispatchFulfilmentHandler().Handle(
            new DispatchFulfilmentCommand(fulfilment2.Id), CancellationToken.None);

        second.IsFailure.Should().BeTrue();
        second.Error!.Code.Should().Be("validation");
        fulfilment2.Status.Should().Be(Fulfilment.Packed);
        orderLine.QtyFulfilled.Should().Be(3m);
    }

    [Fact]
    public async Task DispatchFulfilment_CancelledFulfilmentPlansNothing()
    {
        // A fulfilment of the full 5 is cancelled before dispatch; a
        // second fulfilment of 5 then dispatches cleanly.
        var world = new World();
        var order = await world.SeedAllocatedOrderAsync(qty: 5m, unitPrice: 100m);
        var orderLine = world.Lines.Items.Single(l => l.OrderId == order.Id);

        var fulfilment1 = world.SeedFulfilment(order.Id);
        world.SeedFulfilmentLine(fulfilment1.Id, orderLine.Id, 5m);
        var cancelled = await world.CancelFulfilmentHandler().Handle(
            new CancelFulfilmentCommand(fulfilment1.Id), CancellationToken.None);
        cancelled.IsSuccess.Should().BeTrue();

        var fulfilment2 = world.SeedFulfilment(order.Id);
        world.SeedFulfilmentLine(fulfilment2.Id, orderLine.Id, 5m);
        await world.MarkFulfilmentPickedHandler().Handle(
            new MarkFulfilmentPickedCommand(fulfilment2.Id), CancellationToken.None);
        await world.MarkFulfilmentPackedHandler().Handle(
            new MarkFulfilmentPackedCommand(fulfilment2.Id), CancellationToken.None);
        var dispatched = await world.DispatchFulfilmentHandler().Handle(
            new DispatchFulfilmentCommand(fulfilment2.Id), CancellationToken.None);

        dispatched.IsSuccess.Should().BeTrue();
        orderLine.QtyFulfilled.Should().Be(5m);
    }

    [Fact]
    public async Task MarkFulfilmentDelivered_FromDispatched_Succeeds()
    {
        var world = new World();
        var (_, fulfilment) = await world.SeedDispatchedFulfilmentAsync();

        var result = await world.MarkFulfilmentDeliveredHandler().Handle(
            new MarkFulfilmentDeliveredCommand(fulfilment.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(Fulfilment.Delivered);
    }

    [Fact]
    public async Task MarkFulfilmentDelivered_FromPacked_ReturnsValidation()
    {
        var world = new World();
        var order = await world.SeedAllocatedOrderAsync();
        var orderLine = world.Lines.Items.Single(l => l.OrderId == order.Id);
        var fulfilment = world.SeedFulfilment(order.Id);
        world.SeedFulfilmentLine(fulfilment.Id, orderLine.Id, 2m);
        await world.MarkFulfilmentPickedHandler().Handle(
            new MarkFulfilmentPickedCommand(fulfilment.Id), CancellationToken.None);
        await world.MarkFulfilmentPackedHandler().Handle(
            new MarkFulfilmentPackedCommand(fulfilment.Id), CancellationToken.None);

        var result = await world.MarkFulfilmentDeliveredHandler().Handle(
            new MarkFulfilmentDeliveredCommand(fulfilment.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task CancelFulfilment_FromPacked_Succeeds()
    {
        var world = new World();
        var order = await world.SeedAllocatedOrderAsync();
        var orderLine = world.Lines.Items.Single(l => l.OrderId == order.Id);
        var fulfilment = world.SeedFulfilment(order.Id);
        world.SeedFulfilmentLine(fulfilment.Id, orderLine.Id, 2m);
        await world.MarkFulfilmentPickedHandler().Handle(
            new MarkFulfilmentPickedCommand(fulfilment.Id), CancellationToken.None);
        await world.MarkFulfilmentPackedHandler().Handle(
            new MarkFulfilmentPackedCommand(fulfilment.Id), CancellationToken.None);

        var result = await world.CancelFulfilmentHandler().Handle(
            new CancelFulfilmentCommand(fulfilment.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(Fulfilment.Cancelled);
    }

    [Fact]
    public async Task CancelFulfilment_FromDispatched_ReturnsValidation()
    {
        var world = new World();
        var (_, fulfilment) = await world.SeedDispatchedFulfilmentAsync();

        var result = await world.CancelFulfilmentHandler().Handle(
            new CancelFulfilmentCommand(fulfilment.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        fulfilment.Status.Should().Be(Fulfilment.Dispatched);
    }

    [Fact]
    public async Task CancelFulfilment_UnknownId_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.CancelFulfilmentHandler().Handle(
            new CancelFulfilmentCommand(Guid.NewGuid()), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    // ------------------------------------------------------------------
    // Deliveries.
    // ------------------------------------------------------------------

    [Fact]
    public async Task CreateDelivery_Succeeds_ForDispatchedFulfilment_NoOutbox()
    {
        var world = new World();
        var (_, fulfilment) = await world.SeedDispatchedFulfilmentAsync();

        var result = await world.CreateDeliveryHandler().Handle(
            new CreateDeliveryCommand(new CreateDeliveryRequest(fulfilment.Id, "Delhivery", "TRK-1")),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(Delivery.Created);
        result.Value.Courier.Should().Be("Delhivery");
        result.Value.TrackingNumber.Should().Be("TRK-1");
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task CreateDelivery_ForPackedFulfilment_ReturnsValidation()
    {
        var world = new World();
        var order = await world.SeedAllocatedOrderAsync();
        var orderLine = world.Lines.Items.Single(l => l.OrderId == order.Id);
        var fulfilment = world.SeedFulfilment(order.Id);
        world.SeedFulfilmentLine(fulfilment.Id, orderLine.Id, 2m);
        await world.MarkFulfilmentPickedHandler().Handle(
            new MarkFulfilmentPickedCommand(fulfilment.Id), CancellationToken.None);
        await world.MarkFulfilmentPackedHandler().Handle(
            new MarkFulfilmentPackedCommand(fulfilment.Id), CancellationToken.None);

        var result = await world.CreateDeliveryHandler().Handle(
            new CreateDeliveryCommand(new CreateDeliveryRequest(fulfilment.Id, "Delhivery", null)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task CreateDelivery_UnknownFulfilment_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.CreateDeliveryHandler().Handle(
            new CreateDeliveryCommand(new CreateDeliveryRequest(Guid.NewGuid(), "Delhivery", null)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task MarkDeliveryDelivered_Succeeds_MarksFulfilmentDelivered_EmitsOrderDelivered()
    {
        var world = new World();
        var (order, fulfilment) = await world.SeedDispatchedFulfilmentAsync();
        var delivery = await world.SeedDeliveryAsync(fulfilment.Id);
        await world.MarkDeliveryInTransitHandler().Handle(
            new MarkDeliveryInTransitCommand(delivery.Id), CancellationToken.None);
        world.Outbox.Written.Clear();

        var result = await world.MarkDeliveryDeliveredHandler().Handle(
            new MarkDeliveryDeliveredCommand(delivery.Id, new PodRequest("Receiver", null, "sig-ref", null, null, null, null, null, null)), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(Delivery.Delivered);
        result.Value.DeliveredAt.Should().NotBeNull();
        fulfilment.Status.Should().Be(Fulfilment.Delivered);
        world.Outbox.Written.Should().ContainSingle();
        var (aggregateType, aggregateId, eventType, payload) = world.Outbox.Written[0];
        aggregateType.Should().Be("Delivery");
        aggregateId.Should().Be(delivery.Id);
        eventType.Should().Be(nameof(OrderDelivered));
        var evt = (OrderDelivered)payload;
        evt.OrderId.Should().Be(order.Id);
        evt.FulfilmentId.Should().Be(fulfilment.Id);
        evt.DeliveryId.Should().Be(delivery.Id);
        evt.Courier.Should().Be("Delhivery");
        evt.TrackingNumber.Should().Be("TRK-1");
    }

    [Fact]
    public async Task MarkDeliveryDelivered_FromCreated_ReturnsValidation()
    {
        var world = new World();
        var (_, fulfilment) = await world.SeedDispatchedFulfilmentAsync();
        var delivery = await world.SeedDeliveryAsync(fulfilment.Id);

        var result = await world.MarkDeliveryDeliveredHandler().Handle(
            new MarkDeliveryDeliveredCommand(delivery.Id, new PodRequest("Receiver", null, "sig-ref", null, null, null, null, null, null)), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        delivery.Status.Should().Be(Delivery.Created);
        fulfilment.Status.Should().Be(Fulfilment.Dispatched);
    }

    [Fact]
    public async Task MarkDeliveryDelivered_MissingFulfilment_ReturnsNotFound()
    {
        // In-memory caveat (see the class doc): the handler marks the
        // delivery delivered before looking up its fulfilment, so the
        // delivery stays DELIVERED in memory when the fulfilment is
        // missing. Assert the failure result only — in production the
        // whole SaveChanges rolls back.
        var world = new World();
        var delivery = world.SeedDelivery(Guid.NewGuid(), "Delhivery", "TRK-1");
        delivery.MarkInTransit();

        var result = await world.MarkDeliveryDeliveredHandler().Handle(
            new MarkDeliveryDeliveredCommand(delivery.Id, new PodRequest("Receiver", null, "sig-ref", null, null, null, null, null, null)), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task MarkDeliveryFailed_FromCreated_AndInTransit_Succeeds()
    {
        var world = new World();
        var (_, fulfilment) = await world.SeedDispatchedFulfilmentAsync();
        var delivery1 = await world.SeedDeliveryAsync(fulfilment.Id);
        var failed1 = await world.MarkDeliveryFailedHandler().Handle(
            new MarkDeliveryFailedCommand(delivery1.Id), CancellationToken.None);
        failed1.IsSuccess.Should().BeTrue();
        failed1.Value!.Status.Should().Be(Delivery.Failed);

        var delivery2 = await world.SeedDeliveryAsync(fulfilment.Id);
        await world.MarkDeliveryInTransitHandler().Handle(
            new MarkDeliveryInTransitCommand(delivery2.Id), CancellationToken.None);
        var failed2 = await world.MarkDeliveryFailedHandler().Handle(
            new MarkDeliveryFailedCommand(delivery2.Id), CancellationToken.None);
        failed2.IsSuccess.Should().BeTrue();
        failed2.Value!.Status.Should().Be(Delivery.Failed);
    }

    [Fact]
    public async Task MarkDeliveryFailed_FromDelivered_ReturnsValidation()
    {
        var world = new World();
        var (_, fulfilment) = await world.SeedDispatchedFulfilmentAsync();
        var delivery = await world.SeedDeliveryAsync(fulfilment.Id);
        await world.MarkDeliveryInTransitHandler().Handle(
            new MarkDeliveryInTransitCommand(delivery.Id), CancellationToken.None);
        await world.MarkDeliveryDeliveredHandler().Handle(
            new MarkDeliveryDeliveredCommand(delivery.Id, new PodRequest("Receiver", null, "sig-ref", null, null, null, null, null, null)), CancellationToken.None);

        var result = await world.MarkDeliveryFailedHandler().Handle(
            new MarkDeliveryFailedCommand(delivery.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task MarkDeliveryInTransit_UnknownId_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.MarkDeliveryInTransitHandler().Handle(
            new MarkDeliveryInTransitCommand(Guid.NewGuid()), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    // ------------------------------------------------------------------
    // Queries.
    // ------------------------------------------------------------------

    [Fact]
    public async Task GetChannelById_Found_And_NotFound()
    {
        var world = new World();
        var channel = world.SeedChannel("B2B");

        var found = await world.GetChannelByIdHandler().Handle(
            new GetChannelByIdQuery(channel.Id), CancellationToken.None);
        found.IsSuccess.Should().BeTrue();
        found.Value!.Code.Should().Be("B2B");

        var missing = await world.GetChannelByIdHandler().Handle(
            new GetChannelByIdQuery(Guid.NewGuid()), CancellationToken.None);
        missing.IsFailure.Should().BeTrue();
        missing.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task ListChannels_Pages()
    {
        var world = new World();
        world.SeedChannel("POS");
        world.SeedChannel("B2B");
        world.SeedChannel("OMS");

        var page1 = await world.ListChannelsHandler().Handle(
            new ListChannelsQuery(new PaginationParams(1, 2)), CancellationToken.None);
        page1.IsSuccess.Should().BeTrue();
        page1.Value!.Total.Should().Be(3);
        page1.Value.Items.Should().HaveCount(2);

        var page2 = await world.ListChannelsHandler().Handle(
            new ListChannelsQuery(new PaginationParams(2, 2)), CancellationToken.None);
        page2.Value!.Items.Should().HaveCount(1);
    }

    [Fact]
    public async Task GetB2bCustomerById_Found_And_NotFound()
    {
        var world = new World();
        var customer = world.SeedCustomer("CUST-1");

        var found = await world.GetB2bCustomerByIdHandler().Handle(
            new GetB2bCustomerByIdQuery(customer.Id), CancellationToken.None);
        found.IsSuccess.Should().BeTrue();
        found.Value!.Code.Should().Be("CUST-1");

        var missing = await world.GetB2bCustomerByIdHandler().Handle(
            new GetB2bCustomerByIdQuery(Guid.NewGuid()), CancellationToken.None);
        missing.IsFailure.Should().BeTrue();
        missing.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task ListB2bCustomers_FiltersByStatus()
    {
        var world = new World();
        world.SeedCustomer("CUST-1");
        var blocked = world.SeedCustomer("CUST-2");
        blocked.Block();

        var all = await world.ListB2bCustomersHandler().Handle(
            new ListB2bCustomersQuery(new PaginationParams(1, 20), null), CancellationToken.None);
        all.Value!.Total.Should().Be(2);

        var blockedOnly = await world.ListB2bCustomersHandler().Handle(
            new ListB2bCustomersQuery(new PaginationParams(1, 20), "BLOCKED"), CancellationToken.None);
        blockedOnly.Value!.Total.Should().Be(1);
        blockedOnly.Value.Items[0].Code.Should().Be("CUST-2");
    }

    [Fact]
    public async Task GetOrderById_Found_And_NotFound()
    {
        var world = new World();
        var channel = world.SeedChannel("POS");
        var order = world.SeedOrder(channel.Id);

        var found = await world.GetOrderByIdHandler().Handle(
            new GetOrderByIdQuery(order.Id), CancellationToken.None);
        found.IsSuccess.Should().BeTrue();
        found.Value!.OrderNumber.Should().Be(order.OrderNumber);

        var missing = await world.GetOrderByIdHandler().Handle(
            new GetOrderByIdQuery(Guid.NewGuid()), CancellationToken.None);
        missing.IsFailure.Should().BeTrue();
        missing.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task ListOrders_FiltersByChannelAndStatus()
    {
        var world = new World();
        var pos = world.SeedChannel("POS");
        var b2b = world.SeedChannel("B2B");
        world.SeedOrder(pos.Id, number: "ORD-1");
        var order2 = world.SeedOrder(b2b.Id, number: "ORD-2");
        order2.Confirm();

        var byChannel = await world.ListOrdersHandler().Handle(
            new ListOrdersQuery(new PaginationParams(1, 20), b2b.Id, null, null, null, null),
            CancellationToken.None);
        byChannel.Value!.Total.Should().Be(1);
        byChannel.Value.Items[0].OrderNumber.Should().Be("ORD-2");

        var byStatus = await world.ListOrdersHandler().Handle(
            new ListOrdersQuery(new PaginationParams(1, 20), null, null, null, null, "CONFIRMED"),
            CancellationToken.None);
        byStatus.Value!.Total.Should().Be(1);
        byStatus.Value.Items[0].OrderNumber.Should().Be("ORD-2");

        var all = await world.ListOrdersHandler().Handle(
            new ListOrdersQuery(new PaginationParams(1, 20), null, null, null, null, null),
            CancellationToken.None);
        all.Value!.Total.Should().Be(2);
    }

    [Fact]
    public async Task ListOrderLines_ReturnsOnlyThatOrdersLines_AndNotFoundForUnknownOrder()
    {
        var world = new World();
        var channel = world.SeedChannel("POS");
        var order1 = world.SeedOrder(channel.Id, number: "ORD-1");
        var order2 = world.SeedOrder(channel.Id, number: "ORD-2");
        world.SeedOrderLine(order1.Id, 1m, 100m);
        world.SeedOrderLine(order1.Id, 2m, 50m);
        world.SeedOrderLine(order2.Id, 1m, 99m);

        var lines = await world.ListOrderLinesHandler().Handle(
            new ListOrderLinesQuery(order1.Id, new PaginationParams(1, 20)), CancellationToken.None);
        lines.IsSuccess.Should().BeTrue();
        lines.Value!.Total.Should().Be(2);

        var missing = await world.ListOrderLinesHandler().Handle(
            new ListOrderLinesQuery(Guid.NewGuid(), new PaginationParams(1, 20)), CancellationToken.None);
        missing.IsFailure.Should().BeTrue();
        missing.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task GetCreditCheckById_Found_And_NotFound()
    {
        var world = new World();
        var channel = world.SeedChannel("B2B");
        var customer = world.SeedCustomer("CUST-1");
        var order = world.SeedOrder(channel.Id, customer.Id);
        var check = world.SeedCreditCheck(customer.Id, order.Id, 100m, CreditCheck.Approved);

        var found = await world.GetCreditCheckByIdHandler().Handle(
            new GetCreditCheckByIdQuery(check.Id), CancellationToken.None);
        found.IsSuccess.Should().BeTrue();
        found.Value!.Result.Should().Be(CreditCheck.Approved);

        var missing = await world.GetCreditCheckByIdHandler().Handle(
            new GetCreditCheckByIdQuery(Guid.NewGuid()), CancellationToken.None);
        missing.IsFailure.Should().BeTrue();
        missing.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task ListCreditChecks_FiltersByOrderAndResult()
    {
        var world = new World();
        var channel = world.SeedChannel("B2B");
        var customer = world.SeedCustomer("CUST-1");
        var order1 = world.SeedOrder(channel.Id, customer.Id, number: "ORD-1");
        var order2 = world.SeedOrder(channel.Id, customer.Id, number: "ORD-2");
        world.SeedCreditCheck(customer.Id, order1.Id, 100m, CreditCheck.Approved);
        world.SeedCreditCheck(customer.Id, order1.Id, 100m, CreditCheck.Blocked);
        world.SeedCreditCheck(customer.Id, order2.Id, 100m, CreditCheck.Approved);

        var byOrder = await world.ListCreditChecksHandler().Handle(
            new ListCreditChecksQuery(new PaginationParams(1, 20), null, order1.Id, null),
            CancellationToken.None);
        byOrder.Value!.Total.Should().Be(2);

        var byResult = await world.ListCreditChecksHandler().Handle(
            new ListCreditChecksQuery(new PaginationParams(1, 20), null, null, "BLOCKED"),
            CancellationToken.None);
        byResult.Value!.Total.Should().Be(1);
        byResult.Value.Items[0].OrderId.Should().Be(order1.Id);
    }

    [Fact]
    public async Task GetFulfilmentById_Found_And_NotFound()
    {
        var world = new World();
        var order = await world.SeedAllocatedOrderAsync();
        var fulfilment = world.SeedFulfilment(order.Id);

        var found = await world.GetFulfilmentByIdHandler().Handle(
            new GetFulfilmentByIdQuery(fulfilment.Id), CancellationToken.None);
        found.IsSuccess.Should().BeTrue();
        found.Value!.OrderId.Should().Be(order.Id);

        var missing = await world.GetFulfilmentByIdHandler().Handle(
            new GetFulfilmentByIdQuery(Guid.NewGuid()), CancellationToken.None);
        missing.IsFailure.Should().BeTrue();
        missing.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task ListFulfilments_FiltersByOrderAndStatus()
    {
        var world = new World();
        var order = await world.SeedAllocatedOrderAsync();
        world.SeedFulfilment(order.Id);
        var fulfilment2 = world.SeedFulfilment(order.Id);
        fulfilment2.MarkPicked();
        fulfilment2.MarkPacked();
        fulfilment2.Cancel();

        var byOrder = await world.ListFulfilmentsHandler().Handle(
            new ListFulfilmentsQuery(new PaginationParams(1, 20), order.Id, null, null),
            CancellationToken.None);
        byOrder.Value!.Total.Should().Be(2);

        var byStatus = await world.ListFulfilmentsHandler().Handle(
            new ListFulfilmentsQuery(new PaginationParams(1, 20), null, null, "CANCELLED"),
            CancellationToken.None);
        byStatus.Value!.Total.Should().Be(1);
        byStatus.Value.Items[0].Id.Should().Be(fulfilment2.Id);
    }

    [Fact]
    public async Task ListFulfilmentLines_ReturnsOnlyThatFulfilmentsLines_AndNotFoundForUnknown()
    {
        var world = new World();
        var order = await world.SeedAllocatedOrderAsync();
        var orderLine = world.Lines.Items.Single(l => l.OrderId == order.Id);
        var fulfilment = world.SeedFulfilment(order.Id);
        world.SeedFulfilmentLine(fulfilment.Id, orderLine.Id, 1m);
        world.SeedFulfilmentLine(fulfilment.Id, orderLine.Id, 1m);

        var lines = await world.ListFulfilmentLinesHandler().Handle(
            new ListFulfilmentLinesQuery(fulfilment.Id, new PaginationParams(1, 20)),
            CancellationToken.None);
        lines.IsSuccess.Should().BeTrue();
        lines.Value!.Total.Should().Be(2);

        var missing = await world.ListFulfilmentLinesHandler().Handle(
            new ListFulfilmentLinesQuery(Guid.NewGuid(), new PaginationParams(1, 20)),
            CancellationToken.None);
        missing.IsFailure.Should().BeTrue();
        missing.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task GetDeliveryById_Found_And_NotFound()
    {
        var world = new World();
        var (_, fulfilment) = await world.SeedDispatchedFulfilmentAsync();
        var delivery = await world.SeedDeliveryAsync(fulfilment.Id);

        var found = await world.GetDeliveryByIdHandler().Handle(
            new GetDeliveryByIdQuery(delivery.Id), CancellationToken.None);
        found.IsSuccess.Should().BeTrue();
        found.Value!.FulfilmentId.Should().Be(fulfilment.Id);

        var missing = await world.GetDeliveryByIdHandler().Handle(
            new GetDeliveryByIdQuery(Guid.NewGuid()), CancellationToken.None);
        missing.IsFailure.Should().BeTrue();
        missing.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task ListDeliveries_FiltersByFulfilmentCourierAndStatus()
    {
        var world = new World();
        var (_, fulfilment) = await world.SeedDispatchedFulfilmentAsync();
        await world.SeedDeliveryAsync(fulfilment.Id, courier: "Delhivery");
        var delivery2 = await world.SeedDeliveryAsync(fulfilment.Id, courier: "BlueDart");
        await world.MarkDeliveryInTransitHandler().Handle(
            new MarkDeliveryInTransitCommand(delivery2.Id), CancellationToken.None);

        var byFulfilment = await world.ListDeliveriesHandler().Handle(
            new ListDeliveriesQuery(new PaginationParams(1, 20), fulfilment.Id, null, null),
            CancellationToken.None);
        byFulfilment.Value!.Total.Should().Be(2);

        var byCourier = await world.ListDeliveriesHandler().Handle(
            new ListDeliveriesQuery(new PaginationParams(1, 20), null, "BlueDart", null),
            CancellationToken.None);
        byCourier.Value!.Total.Should().Be(1);
        byCourier.Value.Items[0].Id.Should().Be(delivery2.Id);

        var byStatus = await world.ListDeliveriesHandler().Handle(
            new ListDeliveriesQuery(new PaginationParams(1, 20), null, null, "IN_TRANSIT"),
            CancellationToken.None);
        byStatus.Value!.Total.Should().Be(1);
        byStatus.Value.Items[0].Id.Should().Be(delivery2.Id);
    }

    private sealed class World
    {
        public FakeDatabase Db { get; } = new();
        public Guid TenantId { get; } = Guid.NewGuid();
        public RecordingOutboxWriter Outbox { get; } = new();
        public FakeUnitOfWork Uow { get; }

        public FakeChannelRepository Channels { get; }
        public FakeB2bCustomerRepository Customers { get; }
        public FakeOrderRepository Orders { get; }
        public FakeOrderLineRepository Lines { get; }
        public FakeCreditCheckRepository Checks { get; }
        public FakeFulfilmentRepository Fulfilments { get; }
        public FakeFulfilmentLineRepository FulfilmentLines { get; }
        public FakeDeliveryRepository Deliveries { get; }

        public World()
        {
            Channels = new FakeChannelRepository(Db.Channels);
            Customers = new FakeB2bCustomerRepository(Db.Customers);
            Orders = new FakeOrderRepository(Db.Orders);
            Lines = new FakeOrderLineRepository(Db.Lines);
            Checks = new FakeCreditCheckRepository(Db.Checks);
            Fulfilments = new FakeFulfilmentRepository(Db.Fulfilments);
            FulfilmentLines = new FakeFulfilmentLineRepository(Db.FulfilmentLines);
            Deliveries = new FakeDeliveryRepository(Db.Deliveries);
            Uow = new FakeUnitOfWork();
            Uow.RegisterFlush(Channels.Flush);
            Uow.RegisterFlush(Customers.Flush);
            Uow.RegisterFlush(Orders.Flush);
            Uow.RegisterFlush(Lines.Flush);
            Uow.RegisterFlush(Checks.Flush);
            Uow.RegisterFlush(Fulfilments.Flush);
            Uow.RegisterFlush(FulfilmentLines.Flush);
            Uow.RegisterFlush(Deliveries.Flush);
        }

        public ITenantProvider Tenant => new FixedTenantProvider(TenantId);

        // -- handler factories -------------------------------------------

        public CreateChannelCommandHandler CreateChannelHandler() =>
            new(Channels, Uow, Outbox, Tenant);
        public UpdateChannelCommandHandler UpdateChannelHandler() =>
            new(Channels, Uow);
        public DeleteChannelCommandHandler DeleteChannelHandler() =>
            new(Channels, Orders, Uow);

        public CreateB2bCustomerCommandHandler CreateB2bCustomerHandler() =>
            new(Customers, Uow, Outbox, Tenant);
        public UpdateB2bCustomerCommandHandler UpdateB2bCustomerHandler() =>
            new(Customers, Uow);
        public BlockB2bCustomerCommandHandler BlockB2bCustomerHandler() =>
            new(Customers, Uow);
        public UnblockB2bCustomerCommandHandler UnblockB2bCustomerHandler() =>
            new(Customers, Uow);
        public DeleteB2bCustomerCommandHandler DeleteB2bCustomerHandler() =>
            new(Customers, Orders, Checks, Uow);

        public CreateOrderCommandHandler CreateOrderHandler() =>
            new(Orders, Channels, Customers, Uow);
        public AddOrderLineCommandHandler AddOrderLineHandler() =>
            new(Orders, Lines, Uow);
        public RemoveOrderLineCommandHandler RemoveOrderLineHandler() =>
            new(Orders, Lines, Uow);
        public ConfirmOrderCommandHandler ConfirmOrderHandler() =>
            new(Orders, Lines, Customers, Checks, Uow, Outbox, Tenant);
        public AllocateOrderCommandHandler AllocateOrderHandler() =>
            new(Orders, Lines, Uow);
        public CancelOrderCommandHandler CancelOrderHandler() =>
            new(Orders, Lines, Customers, Uow, Outbox, Tenant);
        public CloseOrderCommandHandler CloseOrderHandler() =>
            new(Orders, Uow);
        public MarkOrderPickedCommandHandler MarkOrderPickedHandler() =>
            new(Orders, Uow);
        public MarkOrderPackedCommandHandler MarkOrderPackedHandler() =>
            new(Orders, Uow);
        public MarkOrderDispatchedCommandHandler MarkOrderDispatchedHandler() =>
            new(Orders, Uow);
        public MarkOrderDeliveredCommandHandler MarkOrderDeliveredHandler() =>
            new(Orders, Uow);

        public RunCreditCheckCommandHandler RunCreditCheckHandler() =>
            new(Orders, Customers, Checks, Uow, Outbox, Tenant);

        public CreateFulfilmentCommandHandler CreateFulfilmentHandler() =>
            new(Fulfilments, Orders, Uow);
        public AddFulfilmentLineCommandHandler AddFulfilmentLineHandler() =>
            new(Fulfilments, FulfilmentLines, Lines, Uow);
        public RemoveFulfilmentLineCommandHandler RemoveFulfilmentLineHandler() =>
            new(Fulfilments, FulfilmentLines, Uow);
        public MarkFulfilmentPickedCommandHandler MarkFulfilmentPickedHandler() =>
            new(Fulfilments, FulfilmentLines, Uow);
        public MarkFulfilmentPackedCommandHandler MarkFulfilmentPackedHandler() =>
            new(Fulfilments, Uow);
        public DispatchFulfilmentCommandHandler DispatchFulfilmentHandler() =>
            new(Fulfilments, FulfilmentLines, Lines, Uow, Outbox, Tenant);
        public MarkFulfilmentDeliveredCommandHandler MarkFulfilmentDeliveredHandler() =>
            new(Fulfilments, Uow);
        public CancelFulfilmentCommandHandler CancelFulfilmentHandler() =>
            new(Fulfilments, Uow);

        public CreateDeliveryCommandHandler CreateDeliveryHandler() =>
            new(Deliveries, Fulfilments, Uow);
        public MarkDeliveryInTransitCommandHandler MarkDeliveryInTransitHandler() =>
            new(Deliveries, Uow);
        public MarkDeliveryDeliveredCommandHandler MarkDeliveryDeliveredHandler() =>
            new(Deliveries, Fulfilments, Uow, Outbox, Tenant);
        public MarkDeliveryFailedCommandHandler MarkDeliveryFailedHandler() =>
            new(Deliveries, Uow);

        public GetChannelByIdQueryHandler GetChannelByIdHandler() => new(Channels);
        public ListChannelsQueryHandler ListChannelsHandler() => new(Channels);
        public GetB2bCustomerByIdQueryHandler GetB2bCustomerByIdHandler() => new(Customers);
        public ListB2bCustomersQueryHandler ListB2bCustomersHandler() => new(Customers);
        public GetOrderByIdQueryHandler GetOrderByIdHandler() => new(Orders);
        public ListOrdersQueryHandler ListOrdersHandler() => new(Orders);
        public ListOrderLinesQueryHandler ListOrderLinesHandler() => new(Orders, Lines);
        public GetCreditCheckByIdQueryHandler GetCreditCheckByIdHandler() => new(Checks);
        public ListCreditChecksQueryHandler ListCreditChecksHandler() => new(Checks);
        public GetFulfilmentByIdQueryHandler GetFulfilmentByIdHandler() => new(Fulfilments);
        public ListFulfilmentsQueryHandler ListFulfilmentsHandler() => new(Fulfilments);
        public ListFulfilmentLinesQueryHandler ListFulfilmentLinesHandler() =>
            new(Fulfilments, FulfilmentLines);
        public GetDeliveryByIdQueryHandler GetDeliveryByIdHandler() => new(Deliveries);
        public ListDeliveriesQueryHandler ListDeliveriesHandler() => new(Deliveries);

        // -- seeds ---------------------------------------------------------

        public Channel SeedChannel(string code, string name = "Channel")
        {
            var channel = Channel.Create(code, name).Value!;
            Channels.Seed(channel);
            return channel;
        }

        public B2bCustomer SeedCustomer(string code, decimal creditLimit = 100000m)
        {
            var customer = B2bCustomer.Create(code, "Acme Traders", null, creditLimit, null).Value!;
            Customers.Seed(customer);
            return customer;
        }

        /// <summary>The fulfilling store seeded orders carry (confirm requires one).</summary>
        public Guid StoreId { get; } = Guid.NewGuid();

        public Order SeedOrder(Guid channelId, Guid? b2bCustomerId = null,
            string number = "ORD-1001", string? key = null, Guid? storeId = null)
        {
            var order = Order.Create(number, channelId, b2bCustomerId, null,
                storeId ?? StoreId, Today, key ?? "key-" + number).Value!;
            Orders.Seed(order);
            return order;
        }

        /// <summary>A draft with no fulfilling store yet — confirm must refuse it.</summary>
        public Order SeedOrderWithoutStore(Guid channelId, string number = "ORD-NOSTORE")
        {
            var order = Order.Create(number, channelId, null, null, null, Today,
                "key-" + number).Value!;
            Orders.Seed(order);
            return order;
        }

        public OrderLine SeedOrderLine(Guid orderId, decimal qty, decimal unitPrice,
            Guid? skuId = null)
        {
            var line = OrderLine.Create(orderId, skuId ?? Guid.NewGuid(), qty, unitPrice).Value!;
            Lines.Seed(line);
            return line;
        }

        public void RecalculateOrder(Guid orderId)
        {
            var order = Orders.Items.Single(o => o.Id == orderId);
            var lines = Lines.Items.Where(l => l.OrderId == orderId).ToList();
            var recalculated = order.Recalculate(lines);
            if (recalculated.IsFailure)
            {
                throw new InvalidOperationException(
                    $"Test seed failed: {recalculated.Error!.Code} — {recalculated.Error.Message}");
            }
        }

        public CreditCheck SeedCreditCheck(Guid b2bCustomerId, Guid orderId,
            decimal requestedAmount, string result)
        {
            var check = CreditCheck.Create(b2bCustomerId, orderId, requestedAmount, result).Value!;
            Checks.Seed(check);
            return check;
        }

        public Fulfilment SeedFulfilment(Guid orderId, Guid? warehouseId = null)
        {
            var fulfilment = Fulfilment.Create(orderId, warehouseId).Value!;
            Fulfilments.Seed(fulfilment);
            return fulfilment;
        }

        public FulfilmentLine SeedFulfilmentLine(Guid fulfilmentId, Guid orderLineId, decimal qty)
        {
            var line = FulfilmentLine.Create(fulfilmentId, orderLineId, qty).Value!;
            FulfilmentLines.Seed(line);
            return line;
        }

        public Delivery SeedDelivery(Guid fulfilmentId, string courier = "Delhivery",
            string? trackingNumber = "TRK-1")
        {
            var delivery = Delivery.Create(fulfilmentId, courier, trackingNumber).Value!;
            Deliveries.Seed(delivery);
            return delivery;
        }

        public async Task<Delivery> SeedDeliveryAsync(Guid fulfilmentId,
            string courier = "Delhivery", string trackingNumber = "TRK-1")
        {
            var created = await CreateDeliveryHandler().Handle(
                new CreateDeliveryCommand(new CreateDeliveryRequest(fulfilmentId, courier, trackingNumber)),
                CancellationToken.None);
            if (created.IsFailure)
            {
                throw new InvalidOperationException(
                    $"Test seed failed: {created.Error!.Code} — {created.Error.Message}");
            }

            return Deliveries.Items.Single(d => d.Id == created.Value!.Id);
        }

        /// <summary>A retail order driven through the real handler to CONFIRMED.</summary>
        public async Task<Order> SeedConfirmedRetailOrderAsync(decimal qty = 2m,
            decimal unitPrice = 100m, string number = "ORD-1001")
        {
            var channel = SeedChannel("POS");
            var order = SeedOrder(channel.Id, number: number);
            SeedOrderLine(order.Id, qty, unitPrice);
            RecalculateOrder(order.Id);

            var confirmed = await ConfirmOrderHandler().Handle(
                new ConfirmOrderCommand(order.Id), CancellationToken.None);
            if (confirmed.IsFailure)
            {
                throw new InvalidOperationException(
                    $"Test seed failed: {confirmed.Error!.Code} — {confirmed.Error.Message}");
            }

            return order;
        }

        /// <summary>A B2B order driven through the real handlers to CONFIRMED.</summary>
        public async Task<Order> SeedConfirmedB2bOrderAsync(decimal qty = 2m,
            decimal unitPrice = 100m, decimal limit = 100000m, string number = "ORD-1001")
        {
            var channel = SeedChannel("B2B");
            var customer = SeedCustomer("CUST-1", limit);
            var order = SeedOrder(channel.Id, customer.Id, number: number);
            SeedOrderLine(order.Id, qty, unitPrice);
            RecalculateOrder(order.Id);

            var checkedResult = await RunCreditCheckHandler().Handle(
                new RunCreditCheckCommand(new RunCreditCheckRequest(order.Id, null)),
                CancellationToken.None);
            if (checkedResult.IsFailure || checkedResult.Value!.Result != CreditCheck.Approved)
            {
                throw new InvalidOperationException(
                    $"Test seed failed: credit check did not approve ({checkedResult.Error?.Message}).");
            }

            var confirmed = await ConfirmOrderHandler().Handle(
                new ConfirmOrderCommand(order.Id), CancellationToken.None);
            if (confirmed.IsFailure)
            {
                throw new InvalidOperationException(
                    $"Test seed failed: {confirmed.Error!.Code} — {confirmed.Error.Message}");
            }

            return order;
        }

        /// <summary>A retail order driven through the real handlers to ALLOCATED.</summary>
        public async Task<Order> SeedAllocatedOrderAsync(decimal qty = 2m,
            decimal unitPrice = 100m, string number = "ORD-1001")
        {
            var order = await SeedConfirmedRetailOrderAsync(qty, unitPrice, number);

            var allocated = await AllocateOrderHandler().Handle(
                new AllocateOrderCommand(order.Id), CancellationToken.None);
            if (allocated.IsFailure)
            {
                throw new InvalidOperationException(
                    $"Test seed failed: {allocated.Error!.Code} — {allocated.Error.Message}");
            }

            return order;
        }

        /// <summary>
        /// An allocated order with one fulfilment driven through the real
        /// handlers to DISPATCHED (the line is fully fulfilled).
        /// </summary>
        public async Task<(Order Order, Fulfilment Fulfilment)> SeedDispatchedFulfilmentAsync(
            decimal qty = 2m, decimal unitPrice = 100m)
        {
            var order = await SeedAllocatedOrderAsync(qty, unitPrice);
            var orderLine = Lines.Items.Single(l => l.OrderId == order.Id);
            var fulfilment = SeedFulfilment(order.Id);
            SeedFulfilmentLine(fulfilment.Id, orderLine.Id, qty);

            var picked = await MarkFulfilmentPickedHandler().Handle(
                new MarkFulfilmentPickedCommand(fulfilment.Id), CancellationToken.None);
            if (picked.IsFailure)
            {
                throw new InvalidOperationException(
                    $"Test seed failed: {picked.Error!.Code} — {picked.Error.Message}");
            }

            var packed = await MarkFulfilmentPackedHandler().Handle(
                new MarkFulfilmentPackedCommand(fulfilment.Id), CancellationToken.None);
            if (packed.IsFailure)
            {
                throw new InvalidOperationException(
                    $"Test seed failed: {packed.Error!.Code} — {packed.Error.Message}");
            }

            var dispatched = await DispatchFulfilmentHandler().Handle(
                new DispatchFulfilmentCommand(fulfilment.Id), CancellationToken.None);
            if (dispatched.IsFailure)
            {
                throw new InvalidOperationException(
                    $"Test seed failed: {dispatched.Error!.Code} — {dispatched.Error.Message}");
            }

            return (order, fulfilment);
        }

        /// <summary>An order driven through the real handlers to DISPATCHED.</summary>
        public async Task<Order> SeedDispatchedOrderAsync(decimal qty = 2m,
            decimal unitPrice = 100m)
        {
            var (order, _) = await SeedDispatchedFulfilmentAsync(qty, unitPrice);

            var picked = await MarkOrderPickedHandler().Handle(
                new MarkOrderPickedCommand(order.Id), CancellationToken.None);
            if (picked.IsFailure)
            {
                throw new InvalidOperationException(
                    $"Test seed failed: {picked.Error!.Code} — {picked.Error.Message}");
            }

            var packed = await MarkOrderPackedHandler().Handle(
                new MarkOrderPackedCommand(order.Id), CancellationToken.None);
            if (packed.IsFailure)
            {
                throw new InvalidOperationException(
                    $"Test seed failed: {packed.Error!.Code} — {packed.Error.Message}");
            }

            var dispatched = await MarkOrderDispatchedHandler().Handle(
                new MarkOrderDispatchedCommand(order.Id), CancellationToken.None);
            if (dispatched.IsFailure)
            {
                throw new InvalidOperationException(
                    $"Test seed failed: {dispatched.Error!.Code} — {dispatched.Error.Message}");
            }

            return order;
        }
    }
}

/// <summary>
/// The shared in-memory store behind the fake repositories: one list per
/// aggregate, so cross-aggregate lookups see the same rows the test seeded,
/// exactly like one DbContext would.
/// </summary>
internal sealed class FakeDatabase
{
    public List<Channel> Channels { get; } = new();
    public List<B2bCustomer> Customers { get; } = new();
    public List<Order> Orders { get; } = new();
    public List<OrderLine> Lines { get; } = new();
    public List<CreditCheck> Checks { get; } = new();
    public List<Fulfilment> Fulfilments { get; } = new();
    public List<FulfilmentLine> FulfilmentLines { get; } = new();
    public List<Delivery> Deliveries { get; } = new();
}

/// <summary>
/// Generic in-memory stand-in for <see cref="IRepository{T}"/>.
/// Mirrors the EF behaviour the handlers rely on: Add assigns a Guid id when
/// the entity has none yet (EF Core generates Guid keys on Add), ListAsync
/// filters, orders deterministically (CreatedAt, then Id) and pages.
/// TenantId is NOT stamped here — the DbContext owns stamping in production.
///
/// One deliberate EF behaviour is staged, not immediate: <see cref="Add"/>
/// holds the entity in a pending list until <see cref="Flush"/> (called by
/// the fake unit of work's SaveChangesAsync), because EF Core queries do
/// not see entities added but not yet saved. AddOrderLine relies on that —
/// it adds the line, lists the order's lines, then adds the new line to
/// the list before recalculating; a naive fake would double-count the new
/// line. <see cref="Remove"/> takes effect immediately (EF Core queries
/// exclude Deleted entities), and <see cref="Seed"/> bypasses staging for
/// test seeds.
/// </summary>
internal class InMemoryRepository<T> : IRepository<T> where T : class
{
    private readonly List<T> _store;
    private readonly List<T> _pending = new();

    public InMemoryRepository() : this(new List<T>())
    {
    }

    public InMemoryRepository(List<T> store)
    {
        _store = store;
    }

    public IReadOnlyList<T> Items => _store;

    public void Seed(T entity)
    {
        _store.Add(entity);
    }

    public void Flush()
    {
        foreach (var entity in _pending)
        {
            _store.Add(entity);
        }

        _pending.Clear();
    }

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

        _pending.Add(entity);
    }

    public void Remove(T entity)
    {
        _store.Remove(entity);
        _pending.Remove(entity);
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
internal sealed class FakeChannelRepository : InMemoryRepository<Channel>, IChannelRepository
{
    public FakeChannelRepository(List<Channel> store) : base(store)
    {
    }
}

internal sealed class FakeB2bCustomerRepository : InMemoryRepository<B2bCustomer>, IB2bCustomerRepository
{
    public FakeB2bCustomerRepository(List<B2bCustomer> store) : base(store)
    {
    }
}

internal sealed class FakeOrderRepository : InMemoryRepository<Order>, IOrderRepository
{
    public FakeOrderRepository(List<Order> store) : base(store)
    {
    }
}

internal sealed class FakeOrderLineRepository : InMemoryRepository<OrderLine>, IOrderLineRepository
{
    public FakeOrderLineRepository(List<OrderLine> store) : base(store)
    {
    }
}

internal sealed class FakeCreditCheckRepository : InMemoryRepository<CreditCheck>, ICreditCheckRepository
{
    public FakeCreditCheckRepository(List<CreditCheck> store) : base(store)
    {
    }
}

internal sealed class FakeFulfilmentRepository : InMemoryRepository<Fulfilment>, IFulfilmentRepository
{
    public FakeFulfilmentRepository(List<Fulfilment> store) : base(store)
    {
    }
}

internal sealed class FakeFulfilmentLineRepository : InMemoryRepository<FulfilmentLine>, IFulfilmentLineRepository
{
    public FakeFulfilmentLineRepository(List<FulfilmentLine> store) : base(store)
    {
    }
}

internal sealed class FakeDeliveryRepository : InMemoryRepository<Delivery>, IDeliveryRepository
{
    public FakeDeliveryRepository(List<Delivery> store) : base(store)
    {
    }
}

internal sealed class FakeUnitOfWork : IUnitOfWork
{
    public int SaveChangesCalls { get; private set; }

    private readonly List<Action> _flush = new();

    public void RegisterFlush(Action flush) => _flush.Add(flush);

    public Task<int> SaveChangesAsync(CancellationToken ct = default)
    {
        SaveChangesCalls++;
        foreach (var flush in _flush)
        {
            flush();
        }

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
