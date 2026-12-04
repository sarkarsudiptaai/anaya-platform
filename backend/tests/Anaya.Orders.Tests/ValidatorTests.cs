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
using Anaya.Shared.Kernel;
using FluentAssertions;
using FluentValidation;
using Xunit;

namespace Anaya.Orders.Tests;

/// <summary>
/// One valid + one invalid case per validator (32 commands + 14 queries =
/// 46). Validators mirror the domain invariants and the DDL CHECK values;
/// uniqueness and state are checked in handlers, never here. Nested rules
/// report PropertyName as Request.&lt;field&gt; — the "Request." prefix is
/// asserted wherever a *Request record is involved, because the Api's 400
/// responses surface these names to clients.
/// </summary>
public sealed class ValidatorTests
{
    private static void Valid<T>(IValidator<T> validator, T instance) =>
        validator.Validate(instance).IsValid.Should().BeTrue();

    private static void Invalid<T>(IValidator<T> validator, T instance, string propertyName) =>
        validator.Validate(instance).Errors.Should()
            .Contain(e => e.PropertyName == propertyName);

    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.UtcNow);

    // ------------------------------------------------------------------
    // Channel commands.
    // ------------------------------------------------------------------

    [Fact]
    public void CreateChannel_Valid_And_Invalid()
    {
        var validator = new CreateChannelCommandValidator();
        Valid(validator, new CreateChannelCommand(new CreateChannelRequest("B2B", "Wholesale")));

        Invalid(validator, new CreateChannelCommand(new CreateChannelRequest("", "Wholesale")),
            "Request.Code");
        Invalid(validator, new CreateChannelCommand(new CreateChannelRequest(new string('C', 65), "Wholesale")),
            "Request.Code");
        Invalid(validator, new CreateChannelCommand(new CreateChannelRequest("B2B", "")),
            "Request.Name");
        Invalid(validator, new CreateChannelCommand(new CreateChannelRequest("B2B", new string('N', 201))),
            "Request.Name");
    }

    [Fact]
    public void UpdateChannel_Valid_And_Invalid()
    {
        var validator = new UpdateChannelCommandValidator();
        Valid(validator, new UpdateChannelCommand(Guid.NewGuid(), new UpdateChannelRequest("Wholesale")));

        Invalid(validator, new UpdateChannelCommand(Guid.Empty, new UpdateChannelRequest("Wholesale")),
            "ChannelId");
        Invalid(validator, new UpdateChannelCommand(Guid.NewGuid(), new UpdateChannelRequest("")),
            "Request.Name");
        Invalid(validator, new UpdateChannelCommand(Guid.NewGuid(), new UpdateChannelRequest(new string('N', 201))),
            "Request.Name");
    }

    [Fact]
    public void DeleteChannel_Valid_And_Invalid()
    {
        var validator = new DeleteChannelCommandValidator();
        Valid(validator, new DeleteChannelCommand(Guid.NewGuid()));

        Invalid(validator, new DeleteChannelCommand(Guid.Empty), "ChannelId");
    }

    // ------------------------------------------------------------------
    // B2B customer commands.
    // ------------------------------------------------------------------

    [Fact]
    public void CreateB2bCustomer_Valid_And_Invalid()
    {
        var validator = new CreateB2bCustomerCommandValidator();
        Valid(validator, new CreateB2bCustomerCommand(
            new CreateB2bCustomerRequest("CUST-1", "Acme Traders", "27AAAAA0000A1Z5", 100000m, "NET30")));

        Invalid(validator, new CreateB2bCustomerCommand(
            new CreateB2bCustomerRequest("", "Acme Traders", null, 100000m, null)),
            "Request.Code");
        Invalid(validator, new CreateB2bCustomerCommand(
            new CreateB2bCustomerRequest(new string('C', 65), "Acme Traders", null, 100000m, null)),
            "Request.Code");
        Invalid(validator, new CreateB2bCustomerCommand(
            new CreateB2bCustomerRequest("CUST-1", "", null, 100000m, null)),
            "Request.LegalName");
        Invalid(validator, new CreateB2bCustomerCommand(
            new CreateB2bCustomerRequest("CUST-1", new string('N', 201), null, 100000m, null)),
            "Request.LegalName");
        Invalid(validator, new CreateB2bCustomerCommand(
            new CreateB2bCustomerRequest("CUST-1", "Acme Traders", new string('G', 16), 100000m, null)),
            "Request.Gstin");
        Invalid(validator, new CreateB2bCustomerCommand(
            new CreateB2bCustomerRequest("CUST-1", "Acme Traders", null, -1m, null)),
            "Request.CreditLimit");
        Invalid(validator, new CreateB2bCustomerCommand(
            new CreateB2bCustomerRequest("CUST-1", "Acme Traders", null, 100000m, new string('P', 201))),
            "Request.PaymentTerms");
    }

    [Fact]
    public void UpdateB2bCustomer_Valid_And_Invalid()
    {
        var validator = new UpdateB2bCustomerCommandValidator();
        Valid(validator, new UpdateB2bCustomerCommand(Guid.NewGuid(),
            new UpdateB2bCustomerRequest("Acme Traders", null, 100000m, null)));

        Invalid(validator, new UpdateB2bCustomerCommand(Guid.Empty,
            new UpdateB2bCustomerRequest("Acme Traders", null, 100000m, null)),
            "B2bCustomerId");
        Invalid(validator, new UpdateB2bCustomerCommand(Guid.NewGuid(),
            new UpdateB2bCustomerRequest("", null, 100000m, null)),
            "Request.LegalName");
        Invalid(validator, new UpdateB2bCustomerCommand(Guid.NewGuid(),
            new UpdateB2bCustomerRequest("Acme Traders", new string('G', 16), 100000m, null)),
            "Request.Gstin");
        Invalid(validator, new UpdateB2bCustomerCommand(Guid.NewGuid(),
            new UpdateB2bCustomerRequest("Acme Traders", null, -1m, null)),
            "Request.CreditLimit");
        Invalid(validator, new UpdateB2bCustomerCommand(Guid.NewGuid(),
            new UpdateB2bCustomerRequest("Acme Traders", null, 100000m, new string('P', 201))),
            "Request.PaymentTerms");
    }

    [Fact]
    public void BlockB2bCustomer_Valid_And_Invalid()
    {
        var validator = new BlockB2bCustomerCommandValidator();
        Valid(validator, new BlockB2bCustomerCommand(Guid.NewGuid()));

        Invalid(validator, new BlockB2bCustomerCommand(Guid.Empty), "B2bCustomerId");
    }

    [Fact]
    public void UnblockB2bCustomer_Valid_And_Invalid()
    {
        var validator = new UnblockB2bCustomerCommandValidator();
        Valid(validator, new UnblockB2bCustomerCommand(Guid.NewGuid()));

        Invalid(validator, new UnblockB2bCustomerCommand(Guid.Empty), "B2bCustomerId");
    }

    [Fact]
    public void DeleteB2bCustomer_Valid_And_Invalid()
    {
        var validator = new DeleteB2bCustomerCommandValidator();
        Valid(validator, new DeleteB2bCustomerCommand(Guid.NewGuid()));

        Invalid(validator, new DeleteB2bCustomerCommand(Guid.Empty), "B2bCustomerId");
    }

    // ------------------------------------------------------------------
    // Order commands.
    // ------------------------------------------------------------------

    [Fact]
    public void CreateOrder_Valid_And_Invalid()
    {
        var validator = new CreateOrderCommandValidator();
        Valid(validator, new CreateOrderCommand(new CreateOrderRequest(
            "ORD-1001", Guid.NewGuid(), null, null, null, Today, "key-1")));

        Invalid(validator, new CreateOrderCommand(new CreateOrderRequest(
            "", Guid.NewGuid(), null, null, null, Today, "key-1")),
            "Request.OrderNumber");
        Invalid(validator, new CreateOrderCommand(new CreateOrderRequest(
            new string('O', 65), Guid.NewGuid(), null, null, null, Today, "key-1")),
            "Request.OrderNumber");
        Invalid(validator, new CreateOrderCommand(new CreateOrderRequest(
            "ORD-1001", Guid.Empty, null, null, null, Today, "key-1")),
            "Request.ChannelId");
        Invalid(validator, new CreateOrderCommand(new CreateOrderRequest(
            "ORD-1001", Guid.NewGuid(), Guid.Empty, null, null, Today, "key-1")),
            "Request.B2bCustomerId");
        Invalid(validator, new CreateOrderCommand(new CreateOrderRequest(
            "ORD-1001", Guid.NewGuid(), null, Guid.Empty, null, Today, "key-1")),
            "Request.CustomerId");
        Invalid(validator, new CreateOrderCommand(new CreateOrderRequest(
            "ORD-1001", Guid.NewGuid(), null, null, Guid.Empty, Today, "key-1")),
            "Request.StoreId");
        Invalid(validator, new CreateOrderCommand(new CreateOrderRequest(
            "ORD-1001", Guid.NewGuid(), null, null, null, default, "key-1")),
            "Request.OrderDate");
        Invalid(validator, new CreateOrderCommand(new CreateOrderRequest(
            "ORD-1001", Guid.NewGuid(), null, null, null, Today, "")),
            "Request.IdempotencyKey");
        Invalid(validator, new CreateOrderCommand(new CreateOrderRequest(
            "ORD-1001", Guid.NewGuid(), null, null, null, Today, new string('K', 129))),
            "Request.IdempotencyKey");
    }

    [Fact]
    public void AddOrderLine_Valid_And_Invalid()
    {
        var validator = new AddOrderLineCommandValidator();
        Valid(validator, new AddOrderLineCommand(Guid.NewGuid(),
            new AddOrderLineRequest(Guid.NewGuid(), 2m, 100m)));

        Invalid(validator, new AddOrderLineCommand(Guid.Empty,
            new AddOrderLineRequest(Guid.NewGuid(), 2m, 100m)),
            "OrderId");
        Invalid(validator, new AddOrderLineCommand(Guid.NewGuid(),
            new AddOrderLineRequest(Guid.Empty, 2m, 100m)),
            "Request.SkuId");
        Invalid(validator, new AddOrderLineCommand(Guid.NewGuid(),
            new AddOrderLineRequest(Guid.NewGuid(), 0m, 100m)),
            "Request.QtyOrdered");
        Invalid(validator, new AddOrderLineCommand(Guid.NewGuid(),
            new AddOrderLineRequest(Guid.NewGuid(), 2m, -1m)),
            "Request.UnitPrice");
    }

    [Fact]
    public void RemoveOrderLine_Valid_And_Invalid()
    {
        var validator = new RemoveOrderLineCommandValidator();
        Valid(validator, new RemoveOrderLineCommand(Guid.NewGuid(), Guid.NewGuid()));

        Invalid(validator, new RemoveOrderLineCommand(Guid.Empty, Guid.NewGuid()), "OrderId");
        Invalid(validator, new RemoveOrderLineCommand(Guid.NewGuid(), Guid.Empty), "OrderLineId");
    }

    [Fact]
    public void ConfirmOrder_Valid_And_Invalid()
    {
        var validator = new ConfirmOrderCommandValidator();
        Valid(validator, new ConfirmOrderCommand(Guid.NewGuid()));

        Invalid(validator, new ConfirmOrderCommand(Guid.Empty), "OrderId");
    }

    [Fact]
    public void AllocateOrder_Valid_And_Invalid()
    {
        var validator = new AllocateOrderCommandValidator();
        Valid(validator, new AllocateOrderCommand(Guid.NewGuid()));

        Invalid(validator, new AllocateOrderCommand(Guid.Empty), "OrderId");
    }

    [Fact]
    public void CancelOrder_Valid_And_Invalid()
    {
        var validator = new CancelOrderCommandValidator();
        Valid(validator, new CancelOrderCommand(Guid.NewGuid()));

        Invalid(validator, new CancelOrderCommand(Guid.Empty), "OrderId");
    }

    [Fact]
    public void CloseOrder_Valid_And_Invalid()
    {
        var validator = new CloseOrderCommandValidator();
        Valid(validator, new CloseOrderCommand(Guid.NewGuid()));

        Invalid(validator, new CloseOrderCommand(Guid.Empty), "OrderId");
    }

    [Fact]
    public void MarkOrderPicked_Valid_And_Invalid()
    {
        var validator = new MarkOrderPickedCommandValidator();
        Valid(validator, new MarkOrderPickedCommand(Guid.NewGuid()));

        Invalid(validator, new MarkOrderPickedCommand(Guid.Empty), "OrderId");
    }

    [Fact]
    public void MarkOrderPacked_Valid_And_Invalid()
    {
        var validator = new MarkOrderPackedCommandValidator();
        Valid(validator, new MarkOrderPackedCommand(Guid.NewGuid()));

        Invalid(validator, new MarkOrderPackedCommand(Guid.Empty), "OrderId");
    }

    [Fact]
    public void MarkOrderDispatched_Valid_And_Invalid()
    {
        var validator = new MarkOrderDispatchedCommandValidator();
        Valid(validator, new MarkOrderDispatchedCommand(Guid.NewGuid()));

        Invalid(validator, new MarkOrderDispatchedCommand(Guid.Empty), "OrderId");
    }

    [Fact]
    public void MarkOrderDelivered_Valid_And_Invalid()
    {
        var validator = new MarkOrderDeliveredCommandValidator();
        Valid(validator, new MarkOrderDeliveredCommand(Guid.NewGuid()));

        Invalid(validator, new MarkOrderDeliveredCommand(Guid.Empty), "OrderId");
    }

    // ------------------------------------------------------------------
    // Credit-check commands.
    // ------------------------------------------------------------------

    [Fact]
    public void RunCreditCheck_Valid_And_Invalid()
    {
        var validator = new RunCreditCheckCommandValidator();
        Valid(validator, new RunCreditCheckCommand(new RunCreditCheckRequest(Guid.NewGuid(), null)));
        Valid(validator, new RunCreditCheckCommand(new RunCreditCheckRequest(Guid.NewGuid(), 5000m)));

        Invalid(validator, new RunCreditCheckCommand(new RunCreditCheckRequest(Guid.Empty, null)),
            "Request.OrderId");
        Invalid(validator, new RunCreditCheckCommand(new RunCreditCheckRequest(Guid.NewGuid(), -1m)),
            "Request.RequestedAmount");
    }

    // ------------------------------------------------------------------
    // Fulfilment commands.
    // ------------------------------------------------------------------

    [Fact]
    public void CreateFulfilment_Valid_And_Invalid()
    {
        var validator = new CreateFulfilmentCommandValidator();
        Valid(validator, new CreateFulfilmentCommand(new CreateFulfilmentRequest(Guid.NewGuid(), null)));
        Valid(validator, new CreateFulfilmentCommand(new CreateFulfilmentRequest(Guid.NewGuid(), Guid.NewGuid())));

        Invalid(validator, new CreateFulfilmentCommand(new CreateFulfilmentRequest(Guid.Empty, null)),
            "Request.OrderId");
        Invalid(validator, new CreateFulfilmentCommand(new CreateFulfilmentRequest(Guid.NewGuid(), Guid.Empty)),
            "Request.WarehouseId");
    }

    [Fact]
    public void AddFulfilmentLine_Valid_And_Invalid()
    {
        var validator = new AddFulfilmentLineCommandValidator();
        Valid(validator, new AddFulfilmentLineCommand(Guid.NewGuid(),
            new AddFulfilmentLineRequest(Guid.NewGuid(), 2m)));

        Invalid(validator, new AddFulfilmentLineCommand(Guid.Empty,
            new AddFulfilmentLineRequest(Guid.NewGuid(), 2m)),
            "FulfilmentId");
        Invalid(validator, new AddFulfilmentLineCommand(Guid.NewGuid(),
            new AddFulfilmentLineRequest(Guid.Empty, 2m)),
            "Request.OrderLineId");
        Invalid(validator, new AddFulfilmentLineCommand(Guid.NewGuid(),
            new AddFulfilmentLineRequest(Guid.NewGuid(), 0m)),
            "Request.Qty");
    }

    [Fact]
    public void RemoveFulfilmentLine_Valid_And_Invalid()
    {
        var validator = new RemoveFulfilmentLineCommandValidator();
        Valid(validator, new RemoveFulfilmentLineCommand(Guid.NewGuid(), Guid.NewGuid()));

        Invalid(validator, new RemoveFulfilmentLineCommand(Guid.Empty, Guid.NewGuid()), "FulfilmentId");
        Invalid(validator, new RemoveFulfilmentLineCommand(Guid.NewGuid(), Guid.Empty), "FulfilmentLineId");
    }

    [Fact]
    public void MarkFulfilmentPicked_Valid_And_Invalid()
    {
        var validator = new MarkFulfilmentPickedCommandValidator();
        Valid(validator, new MarkFulfilmentPickedCommand(Guid.NewGuid()));

        Invalid(validator, new MarkFulfilmentPickedCommand(Guid.Empty), "FulfilmentId");
    }

    [Fact]
    public void MarkFulfilmentPacked_Valid_And_Invalid()
    {
        var validator = new MarkFulfilmentPackedCommandValidator();
        Valid(validator, new MarkFulfilmentPackedCommand(Guid.NewGuid()));

        Invalid(validator, new MarkFulfilmentPackedCommand(Guid.Empty), "FulfilmentId");
    }

    [Fact]
    public void DispatchFulfilment_Valid_And_Invalid()
    {
        var validator = new DispatchFulfilmentCommandValidator();
        Valid(validator, new DispatchFulfilmentCommand(Guid.NewGuid()));

        Invalid(validator, new DispatchFulfilmentCommand(Guid.Empty), "FulfilmentId");
    }

    [Fact]
    public void MarkFulfilmentDelivered_Valid_And_Invalid()
    {
        var validator = new MarkFulfilmentDeliveredCommandValidator();
        Valid(validator, new MarkFulfilmentDeliveredCommand(Guid.NewGuid()));

        Invalid(validator, new MarkFulfilmentDeliveredCommand(Guid.Empty), "FulfilmentId");
    }

    [Fact]
    public void CancelFulfilment_Valid_And_Invalid()
    {
        var validator = new CancelFulfilmentCommandValidator();
        Valid(validator, new CancelFulfilmentCommand(Guid.NewGuid()));

        Invalid(validator, new CancelFulfilmentCommand(Guid.Empty), "FulfilmentId");
    }

    // ------------------------------------------------------------------
    // Delivery commands.
    // ------------------------------------------------------------------

    [Fact]
    public void CreateDelivery_Valid_And_Invalid()
    {
        var validator = new CreateDeliveryCommandValidator();
        Valid(validator, new CreateDeliveryCommand(
            new CreateDeliveryRequest(Guid.NewGuid(), "Delhivery", "TRK-1")));

        Invalid(validator, new CreateDeliveryCommand(
            new CreateDeliveryRequest(Guid.Empty, "Delhivery", null)),
            "Request.FulfilmentId");
        Invalid(validator, new CreateDeliveryCommand(
            new CreateDeliveryRequest(Guid.NewGuid(), "", null)),
            "Request.Courier");
        Invalid(validator, new CreateDeliveryCommand(
            new CreateDeliveryRequest(Guid.NewGuid(), new string('C', 201), null)),
            "Request.Courier");
        Invalid(validator, new CreateDeliveryCommand(
            new CreateDeliveryRequest(Guid.NewGuid(), "Delhivery", new string('T', 129))),
            "Request.TrackingNumber");
    }

    [Fact]
    public void MarkDeliveryInTransit_Valid_And_Invalid()
    {
        var validator = new MarkDeliveryInTransitCommandValidator();
        Valid(validator, new MarkDeliveryInTransitCommand(Guid.NewGuid()));

        Invalid(validator, new MarkDeliveryInTransitCommand(Guid.Empty), "DeliveryId");
    }

    [Fact]
    public void MarkDeliveryDelivered_Valid_And_Invalid()
    {
        var validator = new MarkDeliveryDeliveredCommandValidator();
        Valid(validator, new MarkDeliveryDeliveredCommand(Guid.NewGuid()));

        Invalid(validator, new MarkDeliveryDeliveredCommand(Guid.Empty), "DeliveryId");
    }

    [Fact]
    public void MarkDeliveryFailed_Valid_And_Invalid()
    {
        var validator = new MarkDeliveryFailedCommandValidator();
        Valid(validator, new MarkDeliveryFailedCommand(Guid.NewGuid()));

        Invalid(validator, new MarkDeliveryFailedCommand(Guid.Empty), "DeliveryId");
    }

    // ------------------------------------------------------------------
    // Channel queries.
    // ------------------------------------------------------------------

    [Fact]
    public void ListChannels_Valid_And_Invalid()
    {
        var validator = new ListChannelsQueryValidator();
        Valid(validator, new ListChannelsQuery(new PaginationParams(1, 20)));

        Invalid(validator, new ListChannelsQuery(new PaginationParams(0, 20)), "Paging.Page");
        Invalid(validator, new ListChannelsQuery(new PaginationParams(1, 0)), "Paging.PageSize");
        Invalid(validator, new ListChannelsQuery(new PaginationParams(1, 101)), "Paging.PageSize");
    }

    [Fact]
    public void GetChannelById_Valid_And_Invalid()
    {
        var validator = new GetChannelByIdQueryValidator();
        Valid(validator, new GetChannelByIdQuery(Guid.NewGuid()));

        Invalid(validator, new GetChannelByIdQuery(Guid.Empty), "ChannelId");
    }

    // ------------------------------------------------------------------
    // B2B customer queries.
    // ------------------------------------------------------------------

    [Fact]
    public void ListB2bCustomers_Valid_And_Invalid()
    {
        var validator = new ListB2bCustomersQueryValidator();
        Valid(validator, new ListB2bCustomersQuery(new PaginationParams(1, 20), null));
        Valid(validator, new ListB2bCustomersQuery(new PaginationParams(1, 20), "ACTIVE"));
        Valid(validator, new ListB2bCustomersQuery(new PaginationParams(1, 20), "BLOCKED"));
        Valid(validator, new ListB2bCustomersQuery(new PaginationParams(1, 20), "INACTIVE"));

        Invalid(validator, new ListB2bCustomersQuery(new PaginationParams(0, 20), null), "Paging.Page");
        Invalid(validator, new ListB2bCustomersQuery(new PaginationParams(1, 101), null), "Paging.PageSize");
        Invalid(validator, new ListB2bCustomersQuery(new PaginationParams(1, 20), "CLOSED"), "Status");
    }

    [Fact]
    public void GetB2bCustomerById_Valid_And_Invalid()
    {
        var validator = new GetB2bCustomerByIdQueryValidator();
        Valid(validator, new GetB2bCustomerByIdQuery(Guid.NewGuid()));

        Invalid(validator, new GetB2bCustomerByIdQuery(Guid.Empty), "B2bCustomerId");
    }

    // ------------------------------------------------------------------
    // Order queries.
    // ------------------------------------------------------------------

    [Fact]
    public void ListOrders_Valid_And_Invalid()
    {
        var validator = new ListOrdersQueryValidator();
        Valid(validator, new ListOrdersQuery(new PaginationParams(1, 20), null, null, null, null, null));
        Valid(validator, new ListOrdersQuery(new PaginationParams(1, 20), Guid.NewGuid(), Guid.NewGuid(),
            Guid.NewGuid(), Guid.NewGuid(), "CONFIRMED"));

        Invalid(validator, new ListOrdersQuery(new PaginationParams(0, 20), null, null, null, null, null),
            "Paging.Page");
        Invalid(validator, new ListOrdersQuery(new PaginationParams(1, 101), null, null, null, null, null),
            "Paging.PageSize");
        Invalid(validator, new ListOrdersQuery(new PaginationParams(1, 20), Guid.Empty, null, null, null, null),
            "ChannelId");
        Invalid(validator, new ListOrdersQuery(new PaginationParams(1, 20), null, Guid.Empty, null, null, null),
            "B2bCustomerId");
        Invalid(validator, new ListOrdersQuery(new PaginationParams(1, 20), null, null, Guid.Empty, null, null),
            "CustomerId");
        Invalid(validator, new ListOrdersQuery(new PaginationParams(1, 20), null, null, null, Guid.Empty, null),
            "StoreId");
        Invalid(validator, new ListOrdersQuery(new PaginationParams(1, 20), null, null, null, null, "SHIPPED"),
            "Status");
    }

    [Fact]
    public void GetOrderById_Valid_And_Invalid()
    {
        var validator = new GetOrderByIdQueryValidator();
        Valid(validator, new GetOrderByIdQuery(Guid.NewGuid()));

        Invalid(validator, new GetOrderByIdQuery(Guid.Empty), "OrderId");
    }

    [Fact]
    public void ListOrderLines_Valid_And_Invalid()
    {
        var validator = new ListOrderLinesQueryValidator();
        Valid(validator, new ListOrderLinesQuery(Guid.NewGuid(), new PaginationParams(1, 20)));

        Invalid(validator, new ListOrderLinesQuery(Guid.Empty, new PaginationParams(1, 20)), "OrderId");
        Invalid(validator, new ListOrderLinesQuery(Guid.NewGuid(), new PaginationParams(0, 20)), "Paging.Page");
        Invalid(validator, new ListOrderLinesQuery(Guid.NewGuid(), new PaginationParams(1, 101)), "Paging.PageSize");
    }

    // ------------------------------------------------------------------
    // Credit-check queries.
    // ------------------------------------------------------------------

    [Fact]
    public void ListCreditChecks_Valid_And_Invalid()
    {
        var validator = new ListCreditChecksQueryValidator();
        Valid(validator, new ListCreditChecksQuery(new PaginationParams(1, 20), null, null, null));
        Valid(validator, new ListCreditChecksQuery(new PaginationParams(1, 20), Guid.NewGuid(), Guid.NewGuid(), "APPROVED"));
        Valid(validator, new ListCreditChecksQuery(new PaginationParams(1, 20), null, null, "BLOCKED"));

        Invalid(validator, new ListCreditChecksQuery(new PaginationParams(0, 20), null, null, null), "Paging.Page");
        Invalid(validator, new ListCreditChecksQuery(new PaginationParams(1, 101), null, null, null), "Paging.PageSize");
        Invalid(validator, new ListCreditChecksQuery(new PaginationParams(1, 20), Guid.Empty, null, null), "B2bCustomerId");
        Invalid(validator, new ListCreditChecksQuery(new PaginationParams(1, 20), null, Guid.Empty, null), "OrderId");
        Invalid(validator, new ListCreditChecksQuery(new PaginationParams(1, 20), null, null, "PENDING"), "Result");
    }

    [Fact]
    public void GetCreditCheckById_Valid_And_Invalid()
    {
        var validator = new GetCreditCheckByIdQueryValidator();
        Valid(validator, new GetCreditCheckByIdQuery(Guid.NewGuid()));

        Invalid(validator, new GetCreditCheckByIdQuery(Guid.Empty), "CreditCheckId");
    }

    // ------------------------------------------------------------------
    // Fulfilment queries.
    // ------------------------------------------------------------------

    [Fact]
    public void ListFulfilments_Valid_And_Invalid()
    {
        var validator = new ListFulfilmentsQueryValidator();
        Valid(validator, new ListFulfilmentsQuery(new PaginationParams(1, 20), null, null, null));
        Valid(validator, new ListFulfilmentsQuery(new PaginationParams(1, 20), Guid.NewGuid(), Guid.NewGuid(), "PACKED"));

        Invalid(validator, new ListFulfilmentsQuery(new PaginationParams(0, 20), null, null, null), "Paging.Page");
        Invalid(validator, new ListFulfilmentsQuery(new PaginationParams(1, 101), null, null, null), "Paging.PageSize");
        Invalid(validator, new ListFulfilmentsQuery(new PaginationParams(1, 20), Guid.Empty, null, null), "OrderId");
        Invalid(validator, new ListFulfilmentsQuery(new PaginationParams(1, 20), null, Guid.Empty, null), "WarehouseId");
        Invalid(validator, new ListFulfilmentsQuery(new PaginationParams(1, 20), null, null, "SHIPPED"), "Status");
    }

    [Fact]
    public void GetFulfilmentById_Valid_And_Invalid()
    {
        var validator = new GetFulfilmentByIdQueryValidator();
        Valid(validator, new GetFulfilmentByIdQuery(Guid.NewGuid()));

        Invalid(validator, new GetFulfilmentByIdQuery(Guid.Empty), "FulfilmentId");
    }

    [Fact]
    public void ListFulfilmentLines_Valid_And_Invalid()
    {
        var validator = new ListFulfilmentLinesQueryValidator();
        Valid(validator, new ListFulfilmentLinesQuery(Guid.NewGuid(), new PaginationParams(1, 20)));

        Invalid(validator, new ListFulfilmentLinesQuery(Guid.Empty, new PaginationParams(1, 20)), "FulfilmentId");
        Invalid(validator, new ListFulfilmentLinesQuery(Guid.NewGuid(), new PaginationParams(0, 20)), "Paging.Page");
        Invalid(validator, new ListFulfilmentLinesQuery(Guid.NewGuid(), new PaginationParams(1, 101)), "Paging.PageSize");
    }

    // ------------------------------------------------------------------
    // Delivery queries.
    // ------------------------------------------------------------------

    [Fact]
    public void ListDeliveries_Valid_And_Invalid()
    {
        var validator = new ListDeliveriesQueryValidator();
        Valid(validator, new ListDeliveriesQuery(new PaginationParams(1, 20), null, null, null));
        Valid(validator, new ListDeliveriesQuery(new PaginationParams(1, 20), Guid.NewGuid(), "Delhivery", "CREATED"));

        Invalid(validator, new ListDeliveriesQuery(new PaginationParams(0, 20), null, null, null), "Paging.Page");
        Invalid(validator, new ListDeliveriesQuery(new PaginationParams(1, 101), null, null, null), "Paging.PageSize");
        Invalid(validator, new ListDeliveriesQuery(new PaginationParams(1, 20), Guid.Empty, null, null), "FulfilmentId");
        Invalid(validator, new ListDeliveriesQuery(new PaginationParams(1, 20), null, null, "LOST"), "Status");
    }

    [Fact]
    public void GetDeliveryById_Valid_And_Invalid()
    {
        var validator = new GetDeliveryByIdQueryValidator();
        Valid(validator, new GetDeliveryByIdQuery(Guid.NewGuid()));

        Invalid(validator, new GetDeliveryByIdQuery(Guid.Empty), "DeliveryId");
    }
}
