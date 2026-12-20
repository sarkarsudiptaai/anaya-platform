using Anaya.Orders.Domain;
using FluentAssertions;
using Xunit;

namespace Anaya.Orders.Tests;

/// <summary>
/// Domain tests for the Orders service: every factory's validation cases,
/// the Id fix (every factory assigns a non-empty Guid; two creates give
/// distinct ids — the Catalog v1 Guid.Empty outbox bug must not recur), and
/// the lifecycle transitions (order DRAFT → CONFIRMED → ALLOCATED → PICKED →
/// PACKED → DISPATCHED → DELIVERED → CLOSED, CANCELLED from
/// DRAFT/CONFIRMED/ALLOCATED; fulfilment DRAFT → PICKED → PACKED →
/// DISPATCHED → DELIVERED; delivery CREATED → IN_TRANSIT → DELIVERED;
/// B2B customer block/unblock and credit reserve/release; credit-check
/// result). No database needed. Orders owns the order and the fulfilment
/// — it never touches stock quantities directly; the stock reservation and
/// the fulfilment consumption are Inventory API calls the handlers make,
/// driven by the OrderConfirmed / OrderCancelled events carrying the lines.
/// </summary>
public sealed class DomainTests
{
    private static readonly Guid ChannelId = Guid.NewGuid();
    private static readonly Guid CustomerId = Guid.NewGuid();
    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.UtcNow);

    // ------------------------------------------------------------------
    // Id fix: every factory assigns a non-empty Guid, distinct per create.
    // ------------------------------------------------------------------

    [Fact]
    public void EveryFactory_AssignsNonEmptyDistinctIds()
    {
        var channel1 = Channel.Create("B2B", "Wholesale").Value!;
        var channel2 = Channel.Create("OMS", "Online").Value!;
        channel1.Id.Should().NotBe(Guid.Empty);
        channel1.Id.Should().NotBe(channel2.Id);

        var customer1 = B2bCustomer.Create("CUST-1", "Acme Traders", null, 100000m, null).Value!;
        var customer2 = B2bCustomer.Create("CUST-2", "Beta Traders", null, 50000m, null).Value!;
        customer1.Id.Should().NotBe(Guid.Empty);
        customer1.Id.Should().NotBe(customer2.Id);

        var order1 = Order.Create("ORD-1", channel1.Id, null, null, null, Today, "key-1").Value!;
        var order2 = Order.Create("ORD-2", channel1.Id, null, null, null, Today, "key-2").Value!;
        order1.Id.Should().NotBe(Guid.Empty);
        order1.Id.Should().NotBe(order2.Id);

        var line1 = OrderLine.Create(order1.Id, Guid.NewGuid(), 2m, 100m).Value!;
        var line2 = OrderLine.Create(order1.Id, Guid.NewGuid(), 2m, 100m).Value!;
        line1.Id.Should().NotBe(Guid.Empty);
        line1.Id.Should().NotBe(line2.Id);

        var check1 = CreditCheck.Create(customer1.Id, order1.Id, 5000m, CreditCheck.Approved).Value!;
        var check2 = CreditCheck.Create(customer1.Id, order1.Id, 5000m, CreditCheck.Blocked).Value!;
        check1.Id.Should().NotBe(Guid.Empty);
        check1.Id.Should().NotBe(check2.Id);

        var fulfilment1 = Fulfilment.Create(order1.Id, null).Value!;
        var fulfilment2 = Fulfilment.Create(order1.Id, null).Value!;
        fulfilment1.Id.Should().NotBe(Guid.Empty);
        fulfilment1.Id.Should().NotBe(fulfilment2.Id);

        var fline1 = FulfilmentLine.Create(fulfilment1.Id, line1.Id, 2m).Value!;
        var fline2 = FulfilmentLine.Create(fulfilment1.Id, line1.Id, 2m).Value!;
        fline1.Id.Should().NotBe(Guid.Empty);
        fline1.Id.Should().NotBe(fline2.Id);

        var delivery1 = Delivery.Create(fulfilment1.Id, "Delhivery", null).Value!;
        var delivery2 = Delivery.Create(fulfilment1.Id, "Delhivery", null).Value!;
        delivery1.Id.Should().NotBe(Guid.Empty);
        delivery1.Id.Should().NotBe(delivery2.Id);
    }

    // ------------------------------------------------------------------
    // Channel.
    // ------------------------------------------------------------------

    [Fact]
    public void Channel_Create_Valid_TrimsCodeAndName()
    {
        var channel = Channel.Create("  B2B  ", "  Wholesale  ").Value!;

        channel.Code.Should().Be("B2B");
        channel.Name.Should().Be("Wholesale");
    }

    [Fact]
    public void Channel_Create_EmptyCode_Fails()
    {
        Channel.Create("", "Wholesale").IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Channel_Create_EmptyName_Fails()
    {
        Channel.Create("B2B", "").IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Channel_Update_Valid_RenamesOnly()
    {
        var channel = Channel.Create("B2B", "Wholesale").Value!;

        channel.Update("Wholesale (B2B)").IsSuccess.Should().BeTrue();

        channel.Name.Should().Be("Wholesale (B2B)");
        channel.Code.Should().Be("B2B");
    }

    [Fact]
    public void Channel_Update_EmptyName_Fails()
    {
        var channel = Channel.Create("B2B", "Wholesale").Value!;

        channel.Update("").IsFailure.Should().BeTrue();
        channel.Name.Should().Be("Wholesale");
    }

    // ------------------------------------------------------------------
    // B2bCustomer.
    // ------------------------------------------------------------------

    [Fact]
    public void B2bCustomer_Create_Valid_StartsActiveWithZeroUsed()
    {
        var customer = B2bCustomer.Create("CUST-1", "Acme Traders", "27AAAAA0000A1Z5", 100000m, "NET30").Value!;

        customer.Status.Should().Be(B2bCustomer.Active);
        customer.CreditUsed.Should().Be(0m);
        customer.CreditLimit.Should().Be(100000m);
        customer.Gstin.Should().Be("27AAAAA0000A1Z5");
        customer.PaymentTerms.Should().Be("NET30");
    }

    [Fact]
    public void B2bCustomer_Create_BlankGstinAndTerms_BecomeNull()
    {
        var customer = B2bCustomer.Create("CUST-1", "Acme Traders", "  ", 100000m, "").Value!;

        customer.Gstin.Should().BeNull();
        customer.PaymentTerms.Should().BeNull();
    }

    [Fact]
    public void B2bCustomer_Create_EmptyCode_Fails()
    {
        B2bCustomer.Create("", "Acme Traders", null, 100000m, null).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void B2bCustomer_Create_EmptyLegalName_Fails()
    {
        B2bCustomer.Create("CUST-1", "", null, 100000m, null).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void B2bCustomer_Create_NegativeCreditLimit_Fails()
    {
        B2bCustomer.Create("CUST-1", "Acme Traders", null, -1m, null).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void B2bCustomer_Create_ZeroCreditLimit_Allowed()
    {
        B2bCustomer.Create("CUST-1", "Acme Traders", null, 0m, null).IsSuccess.Should().BeTrue();
    }

    [Fact]
    public void B2bCustomer_Update_Valid_ChangesFields()
    {
        var customer = B2bCustomer.Create("CUST-1", "Acme Traders", null, 100000m, null).Value!;

        customer.Update("Acme Traders Pvt Ltd", "27AAAAA0000A1Z5", 200000m, "NET45").IsSuccess.Should().BeTrue();

        customer.LegalName.Should().Be("Acme Traders Pvt Ltd");
        customer.CreditLimit.Should().Be(200000m);
        customer.PaymentTerms.Should().Be("NET45");
    }

    [Fact]
    public void B2bCustomer_Update_EmptyLegalName_Fails()
    {
        var customer = B2bCustomer.Create("CUST-1", "Acme Traders", null, 100000m, null).Value!;

        customer.Update("", null, 100000m, null).IsFailure.Should().BeTrue();
        customer.LegalName.Should().Be("Acme Traders");
    }

    [Fact]
    public void B2bCustomer_Update_NegativeLimit_Fails()
    {
        var customer = B2bCustomer.Create("CUST-1", "Acme Traders", null, 100000m, null).Value!;

        customer.Update("Acme Traders", null, -1m, null).IsFailure.Should().BeTrue();
        customer.CreditLimit.Should().Be(100000m);
    }

    [Fact]
    public void B2bCustomer_Update_LimitBelowUsed_Fails()
    {
        var customer = B2bCustomer.Create("CUST-1", "Acme Traders", null, 100000m, null).Value!;
        customer.ReserveCredit(60000m).IsSuccess.Should().BeTrue();

        customer.Update("Acme Traders", null, 50000m, null).IsFailure.Should().BeTrue();
        customer.CreditLimit.Should().Be(100000m);
    }

    [Fact]
    public void B2bCustomer_Block_And_Unblock_RoundTrip()
    {
        var customer = B2bCustomer.Create("CUST-1", "Acme Traders", null, 100000m, null).Value!;

        customer.Block().IsSuccess.Should().BeTrue();
        customer.Status.Should().Be(B2bCustomer.Blocked);

        customer.Block().IsFailure.Should().BeTrue();
        customer.Unblock().IsSuccess.Should().BeTrue();
        customer.Status.Should().Be(B2bCustomer.Active);

        customer.Unblock().IsFailure.Should().BeTrue();
    }

    [Fact]
    public void B2bCustomer_ReserveCredit_WithinLimit_Succeeds()
    {
        var customer = B2bCustomer.Create("CUST-1", "Acme Traders", null, 100000m, null).Value!;

        customer.ReserveCredit(40000m).IsSuccess.Should().BeTrue();

        customer.CreditUsed.Should().Be(40000m);
    }

    [Fact]
    public void B2bCustomer_ReserveCredit_OverLimit_Fails()
    {
        var customer = B2bCustomer.Create("CUST-1", "Acme Traders", null, 100000m, null).Value!;

        customer.ReserveCredit(100001m).IsFailure.Should().BeTrue();
        customer.CreditUsed.Should().Be(0m);
    }

    [Fact]
    public void B2bCustomer_ReserveCredit_BlockedCustomer_Fails()
    {
        var customer = B2bCustomer.Create("CUST-1", "Acme Traders", null, 100000m, null).Value!;
        customer.Block();

        customer.ReserveCredit(1000m).IsFailure.Should().BeTrue();
        customer.CreditUsed.Should().Be(0m);
    }

    [Fact]
    public void B2bCustomer_ReserveCredit_NegativeAmount_Fails()
    {
        var customer = B2bCustomer.Create("CUST-1", "Acme Traders", null, 100000m, null).Value!;

        customer.ReserveCredit(-1m).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void B2bCustomer_ReleaseCredit_WithinUsed_Succeeds()
    {
        var customer = B2bCustomer.Create("CUST-1", "Acme Traders", null, 100000m, null).Value!;
        customer.ReserveCredit(40000m);

        customer.ReleaseCredit(15000m).IsSuccess.Should().BeTrue();

        customer.CreditUsed.Should().Be(25000m);
    }

    [Fact]
    public void B2bCustomer_ReleaseCredit_MoreThanUsed_Fails()
    {
        var customer = B2bCustomer.Create("CUST-1", "Acme Traders", null, 100000m, null).Value!;
        customer.ReserveCredit(40000m);

        customer.ReleaseCredit(40001m).IsFailure.Should().BeTrue();
        customer.CreditUsed.Should().Be(40000m);
    }

    [Fact]
    public void B2bCustomer_ReleaseCredit_NegativeAmount_Fails()
    {
        var customer = B2bCustomer.Create("CUST-1", "Acme Traders", null, 100000m, null).Value!;

        customer.ReleaseCredit(-1m).IsFailure.Should().BeTrue();
    }

    // ------------------------------------------------------------------
    // Order.
    // ------------------------------------------------------------------

    [Fact]
    public void Order_Create_Valid_StartsDraftWithZeroTotal()
    {
        var order = Order.Create("ORD-1001", ChannelId, null, CustomerId, null, Today, "key-1").Value!;

        order.Status.Should().Be(Order.Draft);
        order.OrderNumber.Should().Be("ORD-1001");
        order.ChannelId.Should().Be(ChannelId);
        order.B2bCustomerId.Should().BeNull();
        order.CustomerId.Should().Be(CustomerId);
        order.StoreId.Should().BeNull();
        order.OrderDate.Should().Be(Today);
        order.TotalAmount.Should().Be(0m);
        order.IdempotencyKey.Should().Be("key-1");
    }

    [Fact]
    public void Order_Create_TrimsNumberAndKey()
    {
        var order = Order.Create("  ORD-1001  ", ChannelId, null, null, null, Today, "  key-1  ").Value!;

        order.OrderNumber.Should().Be("ORD-1001");
        order.IdempotencyKey.Should().Be("key-1");
    }

    [Fact]
    public void Order_Create_EmptyOrderNumber_Fails()
    {
        Order.Create("", ChannelId, null, null, null, Today, "key-1").IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Order_Create_EmptyChannelId_Fails()
    {
        Order.Create("ORD-1001", Guid.Empty, null, null, null, Today, "key-1").IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Order_Create_EmptyB2bCustomerId_Fails()
    {
        Order.Create("ORD-1001", ChannelId, Guid.Empty, null, null, Today, "key-1").IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Order_Create_EmptyCustomerId_Fails()
    {
        Order.Create("ORD-1001", ChannelId, null, Guid.Empty, null, Today, "key-1").IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Order_Create_EmptyStoreId_Fails()
    {
        Order.Create("ORD-1001", ChannelId, null, null, Guid.Empty, Today, "key-1").IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Order_Create_DefaultOrderDate_Fails()
    {
        Order.Create("ORD-1001", ChannelId, null, null, null, default, "key-1").IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Order_Create_EmptyIdempotencyKey_Fails()
    {
        Order.Create("ORD-1001", ChannelId, null, null, null, Today, "").IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Order_Recalculate_SumsLineTotals()
    {
        var order = Order.Create("ORD-1001", ChannelId, null, null, null, Today, "key-1").Value!;
        var lines = new[]
        {
            OrderLine.Create(order.Id, Guid.NewGuid(), 2m, 100m).Value!,
            OrderLine.Create(order.Id, Guid.NewGuid(), 3m, 50m).Value!,
        };

        order.Recalculate(lines).IsSuccess.Should().BeTrue();

        order.TotalAmount.Should().Be(350m);
    }

    [Fact]
    public void Order_Recalculate_NonDraft_Fails()
    {
        var order = Order.Create("ORD-1001", ChannelId, null, null, null, Today, "key-1").Value!;
        order.Confirm();
        var lines = new[] { OrderLine.Create(order.Id, Guid.NewGuid(), 1m, 100m).Value! };

        order.Recalculate(lines).IsFailure.Should().BeTrue();
        order.TotalAmount.Should().Be(0m);
    }

    [Fact]
    public void Order_Lifecycle_DraftToClosed()
    {
        var order = Order.Create("ORD-1001", ChannelId, null, null, null, Today, "key-1").Value!;

        order.Confirm().IsSuccess.Should().BeTrue();
        order.Status.Should().Be(Order.Confirmed);

        order.Allocate().IsSuccess.Should().BeTrue();
        order.Status.Should().Be(Order.Allocated);

        order.MarkPicked().IsSuccess.Should().BeTrue();
        order.Status.Should().Be(Order.Picked);

        order.MarkPacked().IsSuccess.Should().BeTrue();
        order.Status.Should().Be(Order.Packed);

        order.MarkDispatched().IsSuccess.Should().BeTrue();
        order.Status.Should().Be(Order.Dispatched);

        order.MarkDelivered().IsSuccess.Should().BeTrue();
        order.Status.Should().Be(Order.Delivered);

        order.Close().IsSuccess.Should().BeTrue();
        order.Status.Should().Be(Order.Closed);
    }

    [Fact]
    public void Order_Confirm_NonDraft_Fails()
    {
        var order = Order.Create("ORD-1001", ChannelId, null, null, null, Today, "key-1").Value!;
        order.Confirm();

        order.Confirm().IsFailure.Should().BeTrue();
        order.Status.Should().Be(Order.Confirmed);
    }

    [Fact]
    public void Order_Allocate_Draft_Fails()
    {
        var order = Order.Create("ORD-1001", ChannelId, null, null, null, Today, "key-1").Value!;

        order.Allocate().IsFailure.Should().BeTrue();
        order.Status.Should().Be(Order.Draft);
    }

    [Fact]
    public void Order_MarkPicked_Confirmed_Fails()
    {
        var order = Order.Create("ORD-1001", ChannelId, null, null, null, Today, "key-1").Value!;
        order.Confirm();

        order.MarkPicked().IsFailure.Should().BeTrue();
        order.Status.Should().Be(Order.Confirmed);
    }

    [Fact]
    public void Order_MarkPacked_Allocated_Fails()
    {
        var order = Order.Create("ORD-1001", ChannelId, null, null, null, Today, "key-1").Value!;
        order.Confirm();
        order.Allocate();

        order.MarkPacked().IsFailure.Should().BeTrue();
        order.Status.Should().Be(Order.Allocated);
    }

    [Fact]
    public void Order_MarkDispatched_Picked_Fails()
    {
        var order = Order.Create("ORD-1001", ChannelId, null, null, null, Today, "key-1").Value!;
        order.Confirm();
        order.Allocate();
        order.MarkPicked();

        order.MarkDispatched().IsFailure.Should().BeTrue();
        order.Status.Should().Be(Order.Picked);
    }

    [Fact]
    public void Order_MarkDelivered_Packed_Fails()
    {
        var order = Order.Create("ORD-1001", ChannelId, null, null, null, Today, "key-1").Value!;
        order.Confirm();
        order.Allocate();
        order.MarkPicked();
        order.MarkPacked();

        order.MarkDelivered().IsFailure.Should().BeTrue();
        order.Status.Should().Be(Order.Packed);
    }

    [Fact]
    public void Order_Close_DeliveredOnly_Fails()
    {
        var order = Order.Create("ORD-1001", ChannelId, null, null, null, Today, "key-1").Value!;
        order.Confirm();

        order.Close().IsFailure.Should().BeTrue();
        order.Status.Should().Be(Order.Confirmed);
    }

    [Fact]
    public void Order_Cancel_FromDraft_Succeeds()
    {
        var order = Order.Create("ORD-1001", ChannelId, null, null, null, Today, "key-1").Value!;

        order.Cancel().IsSuccess.Should().BeTrue();
        order.Status.Should().Be(Order.Cancelled);
    }

    [Fact]
    public void Order_Cancel_FromConfirmed_Succeeds()
    {
        var order = Order.Create("ORD-1001", ChannelId, null, null, null, Today, "key-1").Value!;
        order.Confirm();

        order.Cancel().IsSuccess.Should().BeTrue();
        order.Status.Should().Be(Order.Cancelled);
    }

    [Fact]
    public void Order_Cancel_FromAllocated_Succeeds()
    {
        var order = Order.Create("ORD-1001", ChannelId, null, null, null, Today, "key-1").Value!;
        order.Confirm();
        order.Allocate();

        order.Cancel().IsSuccess.Should().BeTrue();
        order.Status.Should().Be(Order.Cancelled);
    }

    [Fact]
    public void Order_Cancel_FromPicked_Fails()
    {
        var order = Order.Create("ORD-1001", ChannelId, null, null, null, Today, "key-1").Value!;
        order.Confirm();
        order.Allocate();
        order.MarkPicked();

        order.Cancel().IsFailure.Should().BeTrue();
        order.Status.Should().Be(Order.Picked);
    }

    [Fact]
    public void Order_Cancel_FromDelivered_Fails()
    {
        var order = Order.Create("ORD-1001", ChannelId, null, null, null, Today, "key-1").Value!;
        order.Confirm();
        order.Allocate();
        order.MarkPicked();
        order.MarkPacked();
        order.MarkDispatched();
        order.MarkDelivered();

        order.Cancel().IsFailure.Should().BeTrue();
        order.Status.Should().Be(Order.Delivered);
    }

    // ------------------------------------------------------------------
    // OrderLine.
    // ------------------------------------------------------------------

    [Fact]
    public void OrderLine_Create_Valid_DerivesLineTotal()
    {
        var line = OrderLine.Create(Guid.NewGuid(), Guid.NewGuid(), 3m, 99.50m).Value!;

        line.LineTotal.Should().Be(298.50m);
        line.QtyAllocated.Should().Be(0m);
        line.QtyFulfilled.Should().Be(0m);
    }

    [Fact]
    public void OrderLine_Create_EmptyOrderId_Fails()
    {
        OrderLine.Create(Guid.Empty, Guid.NewGuid(), 1m, 100m).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void OrderLine_Create_EmptySkuId_Fails()
    {
        OrderLine.Create(Guid.NewGuid(), Guid.Empty, 1m, 100m).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void OrderLine_Create_ZeroQty_Fails()
    {
        OrderLine.Create(Guid.NewGuid(), Guid.NewGuid(), 0m, 100m).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void OrderLine_Create_NegativeQty_Fails()
    {
        OrderLine.Create(Guid.NewGuid(), Guid.NewGuid(), -1m, 100m).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void OrderLine_Create_NegativeUnitPrice_Fails()
    {
        OrderLine.Create(Guid.NewGuid(), Guid.NewGuid(), 1m, -1m).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void OrderLine_Create_ZeroUnitPrice_Allowed()
    {
        OrderLine.Create(Guid.NewGuid(), Guid.NewGuid(), 1m, 0m).IsSuccess.Should().BeTrue();
    }

    [Fact]
    public void OrderLine_AllocateAll_MarksWholeQty()
    {
        var line = OrderLine.Create(Guid.NewGuid(), Guid.NewGuid(), 5m, 100m).Value!;

        line.AllocateAll().IsSuccess.Should().BeTrue();

        line.QtyAllocated.Should().Be(5m);
    }

    [Fact]
    public void OrderLine_AllocateAll_Twice_Fails()
    {
        var line = OrderLine.Create(Guid.NewGuid(), Guid.NewGuid(), 5m, 100m).Value!;
        line.AllocateAll();

        line.AllocateAll().IsFailure.Should().BeTrue();
        line.QtyAllocated.Should().Be(5m);
    }

    [Fact]
    public void OrderLine_Fulfil_Partial_ThenFull()
    {
        var line = OrderLine.Create(Guid.NewGuid(), Guid.NewGuid(), 5m, 100m).Value!;

        line.Fulfil(2m).IsSuccess.Should().BeTrue();
        line.QtyFulfilled.Should().Be(2m);

        line.Fulfil(3m).IsSuccess.Should().BeTrue();
        line.QtyFulfilled.Should().Be(5m);
    }

    [Fact]
    public void OrderLine_Fulfil_OverOrdered_Fails()
    {
        var line = OrderLine.Create(Guid.NewGuid(), Guid.NewGuid(), 5m, 100m).Value!;
        line.Fulfil(4m);

        line.Fulfil(2m).IsFailure.Should().BeTrue();
        line.QtyFulfilled.Should().Be(4m);
    }

    [Fact]
    public void OrderLine_Fulfil_ZeroOrNegative_Fails()
    {
        var line = OrderLine.Create(Guid.NewGuid(), Guid.NewGuid(), 5m, 100m).Value!;

        line.Fulfil(0m).IsFailure.Should().BeTrue();
        line.Fulfil(-1m).IsFailure.Should().BeTrue();
        line.QtyFulfilled.Should().Be(0m);
    }

    // ------------------------------------------------------------------
    // CreditCheck.
    // ------------------------------------------------------------------

    [Fact]
    public void CreditCheck_Create_Approved_StartsWithCheckedAt()
    {
        var check = CreditCheck.Create(Guid.NewGuid(), Guid.NewGuid(), 5000m, CreditCheck.Approved).Value!;

        check.Result.Should().Be(CreditCheck.Approved);
        check.RequestedAmount.Should().Be(5000m);
        check.CheckedAt.Should().BeCloseTo(DateTimeOffset.UtcNow, TimeSpan.FromMinutes(1));
    }

    [Fact]
    public void CreditCheck_Create_Blocked_Allowed()
    {
        var check = CreditCheck.Create(Guid.NewGuid(), Guid.NewGuid(), 5000m, CreditCheck.Blocked).Value!;

        check.Result.Should().Be(CreditCheck.Blocked);
    }

    [Fact]
    public void CreditCheck_Create_EmptyB2bCustomerId_Fails()
    {
        CreditCheck.Create(Guid.Empty, Guid.NewGuid(), 5000m, CreditCheck.Approved).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void CreditCheck_Create_EmptyOrderId_Fails()
    {
        CreditCheck.Create(Guid.NewGuid(), Guid.Empty, 5000m, CreditCheck.Approved).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void CreditCheck_Create_NegativeAmount_Fails()
    {
        CreditCheck.Create(Guid.NewGuid(), Guid.NewGuid(), -1m, CreditCheck.Approved).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void CreditCheck_Create_ZeroAmount_Allowed()
    {
        CreditCheck.Create(Guid.NewGuid(), Guid.NewGuid(), 0m, CreditCheck.Approved).IsSuccess.Should().BeTrue();
    }

    [Fact]
    public void CreditCheck_Create_InvalidResult_Fails()
    {
        CreditCheck.Create(Guid.NewGuid(), Guid.NewGuid(), 5000m, "PENDING").IsFailure.Should().BeTrue();
    }

    // ------------------------------------------------------------------
    // Fulfilment.
    // ------------------------------------------------------------------

    [Fact]
    public void Fulfilment_Create_Valid_StartsDraft()
    {
        var fulfilment = Fulfilment.Create(Guid.NewGuid(), Guid.NewGuid()).Value!;

        fulfilment.Status.Should().Be(Fulfilment.Draft);
        fulfilment.ShippedAt.Should().BeNull();
    }

    [Fact]
    public void Fulfilment_Create_NullWarehouse_Allowed()
    {
        var fulfilment = Fulfilment.Create(Guid.NewGuid(), null).Value!;

        fulfilment.WarehouseId.Should().BeNull();
    }

    [Fact]
    public void Fulfilment_Create_EmptyOrderId_Fails()
    {
        Fulfilment.Create(Guid.Empty, null).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Fulfilment_Create_EmptyWarehouseId_Fails()
    {
        Fulfilment.Create(Guid.NewGuid(), Guid.Empty).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Fulfilment_Lifecycle_DraftToDelivered()
    {
        var fulfilment = Fulfilment.Create(Guid.NewGuid(), null).Value!;

        fulfilment.MarkPicked().IsSuccess.Should().BeTrue();
        fulfilment.Status.Should().Be(Fulfilment.Picked);

        fulfilment.MarkPacked().IsSuccess.Should().BeTrue();
        fulfilment.Status.Should().Be(Fulfilment.Packed);

        fulfilment.Dispatch().IsSuccess.Should().BeTrue();
        fulfilment.Status.Should().Be(Fulfilment.Dispatched);
        fulfilment.ShippedAt.Should().NotBeNull();

        fulfilment.MarkDelivered().IsSuccess.Should().BeTrue();
        fulfilment.Status.Should().Be(Fulfilment.Delivered);
    }

    [Fact]
    public void Fulfilment_MarkPicked_NonDraft_Fails()
    {
        var fulfilment = Fulfilment.Create(Guid.NewGuid(), null).Value!;
        fulfilment.MarkPicked();

        fulfilment.MarkPicked().IsFailure.Should().BeTrue();
        fulfilment.Status.Should().Be(Fulfilment.Picked);
    }

    [Fact]
    public void Fulfilment_MarkPacked_Draft_Fails()
    {
        var fulfilment = Fulfilment.Create(Guid.NewGuid(), null).Value!;

        fulfilment.MarkPacked().IsFailure.Should().BeTrue();
        fulfilment.Status.Should().Be(Fulfilment.Draft);
    }

    [Fact]
    public void Fulfilment_Dispatch_Picked_Fails()
    {
        var fulfilment = Fulfilment.Create(Guid.NewGuid(), null).Value!;
        fulfilment.MarkPicked();

        fulfilment.Dispatch().IsFailure.Should().BeTrue();
        fulfilment.Status.Should().Be(Fulfilment.Picked);
        fulfilment.ShippedAt.Should().BeNull();
    }

    [Fact]
    public void Fulfilment_MarkDelivered_Packed_Fails()
    {
        var fulfilment = Fulfilment.Create(Guid.NewGuid(), null).Value!;
        fulfilment.MarkPicked();
        fulfilment.MarkPacked();

        fulfilment.MarkDelivered().IsFailure.Should().BeTrue();
        fulfilment.Status.Should().Be(Fulfilment.Packed);
    }

    [Fact]
    public void Fulfilment_Cancel_FromDraft_Succeeds()
    {
        var fulfilment = Fulfilment.Create(Guid.NewGuid(), null).Value!;

        fulfilment.Cancel().IsSuccess.Should().BeTrue();
        fulfilment.Status.Should().Be(Fulfilment.Cancelled);
    }

    [Fact]
    public void Fulfilment_Cancel_FromPicked_Succeeds()
    {
        var fulfilment = Fulfilment.Create(Guid.NewGuid(), null).Value!;
        fulfilment.MarkPicked();

        fulfilment.Cancel().IsSuccess.Should().BeTrue();
        fulfilment.Status.Should().Be(Fulfilment.Cancelled);
    }

    [Fact]
    public void Fulfilment_Cancel_FromPacked_Succeeds()
    {
        var fulfilment = Fulfilment.Create(Guid.NewGuid(), null).Value!;
        fulfilment.MarkPicked();
        fulfilment.MarkPacked();

        fulfilment.Cancel().IsSuccess.Should().BeTrue();
        fulfilment.Status.Should().Be(Fulfilment.Cancelled);
    }

    [Fact]
    public void Fulfilment_Cancel_FromDispatched_Fails()
    {
        var fulfilment = Fulfilment.Create(Guid.NewGuid(), null).Value!;
        fulfilment.MarkPicked();
        fulfilment.MarkPacked();
        fulfilment.Dispatch();

        fulfilment.Cancel().IsFailure.Should().BeTrue();
        fulfilment.Status.Should().Be(Fulfilment.Dispatched);
    }

    [Fact]
    public void Fulfilment_Cancel_FromDelivered_Fails()
    {
        var fulfilment = Fulfilment.Create(Guid.NewGuid(), null).Value!;
        fulfilment.MarkPicked();
        fulfilment.MarkPacked();
        fulfilment.Dispatch();
        fulfilment.MarkDelivered();

        fulfilment.Cancel().IsFailure.Should().BeTrue();
        fulfilment.Status.Should().Be(Fulfilment.Delivered);
    }

    // ------------------------------------------------------------------
    // FulfilmentLine.
    // ------------------------------------------------------------------

    [Fact]
    public void FulfilmentLine_Create_Valid()
    {
        var line = FulfilmentLine.Create(Guid.NewGuid(), Guid.NewGuid(), 2m).Value!;

        line.Qty.Should().Be(2m);
        line.CreatedAt.Should().BeCloseTo(DateTimeOffset.UtcNow, TimeSpan.FromMinutes(1));
    }

    [Fact]
    public void FulfilmentLine_Create_EmptyFulfilmentId_Fails()
    {
        FulfilmentLine.Create(Guid.Empty, Guid.NewGuid(), 2m).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void FulfilmentLine_Create_EmptyOrderLineId_Fails()
    {
        FulfilmentLine.Create(Guid.NewGuid(), Guid.Empty, 2m).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void FulfilmentLine_Create_ZeroQty_Fails()
    {
        FulfilmentLine.Create(Guid.NewGuid(), Guid.NewGuid(), 0m).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void FulfilmentLine_Create_NegativeQty_Fails()
    {
        FulfilmentLine.Create(Guid.NewGuid(), Guid.NewGuid(), -1m).IsFailure.Should().BeTrue();
    }

    // ------------------------------------------------------------------
    // Delivery.
    // ------------------------------------------------------------------

    [Fact]
    public void Delivery_Create_Valid_StartsCreated_TrimsCourier()
    {
        var delivery = Delivery.Create(Guid.NewGuid(), "  Delhivery  ", "  TRK-1  ").Value!;

        delivery.Status.Should().Be(Delivery.Created);
        delivery.Courier.Should().Be("Delhivery");
        delivery.TrackingNumber.Should().Be("TRK-1");
        delivery.DeliveredAt.Should().BeNull();
    }

    [Fact]
    public void Delivery_Create_BlankTrackingNumber_BecomesNull()
    {
        var delivery = Delivery.Create(Guid.NewGuid(), "Delhivery", "  ").Value!;

        delivery.TrackingNumber.Should().BeNull();
    }

    [Fact]
    public void Delivery_Create_EmptyFulfilmentId_Fails()
    {
        Delivery.Create(Guid.Empty, "Delhivery", null).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Delivery_Create_EmptyCourier_Fails()
    {
        Delivery.Create(Guid.NewGuid(), "", null).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Delivery_Lifecycle_CreatedToDelivered()
    {
        var delivery = Delivery.Create(Guid.NewGuid(), "Delhivery", null).Value!;

        delivery.MarkInTransit().IsSuccess.Should().BeTrue();
        delivery.Status.Should().Be(Delivery.InTransit);

        delivery.MarkDelivered("Receiver", false, "sig-ref", null, null, null, null, null, null).IsSuccess.Should().BeTrue();
        delivery.Status.Should().Be(Delivery.Delivered);
        delivery.DeliveredAt.Should().NotBeNull();
    }

    [Fact]
    public void Delivery_MarkInTransit_NonCreated_Fails()
    {
        var delivery = Delivery.Create(Guid.NewGuid(), "Delhivery", null).Value!;
        delivery.MarkInTransit();

        delivery.MarkInTransit().IsFailure.Should().BeTrue();
        delivery.Status.Should().Be(Delivery.InTransit);
    }

    [Fact]
    public void Delivery_MarkDelivered_Created_Fails()
    {
        var delivery = Delivery.Create(Guid.NewGuid(), "Delhivery", null).Value!;

        delivery.MarkDelivered().IsFailure.Should().BeTrue();
        delivery.Status.Should().Be(Delivery.Created);
        delivery.DeliveredAt.Should().BeNull();
    }

    [Fact]
    public void Delivery_MarkFailed_FromCreated_Succeeds()
    {
        var delivery = Delivery.Create(Guid.NewGuid(), "Delhivery", null).Value!;

        delivery.MarkFailed().IsSuccess.Should().BeTrue();
        delivery.Status.Should().Be(Delivery.Failed);
    }

    [Fact]
    public void Delivery_MarkFailed_FromInTransit_Succeeds()
    {
        var delivery = Delivery.Create(Guid.NewGuid(), "Delhivery", null).Value!;
        delivery.MarkInTransit();

        delivery.MarkFailed().IsSuccess.Should().BeTrue();
        delivery.Status.Should().Be(Delivery.Failed);
    }

    [Fact]
    public void Delivery_MarkFailed_FromDelivered_Fails()
    {
        var delivery = Delivery.Create(Guid.NewGuid(), "Delhivery", null).Value!;
        delivery.MarkInTransit();
        delivery.MarkDelivered("Receiver", false, "sig-ref", null, null, null, null, null, null);

        delivery.MarkFailed().IsFailure.Should().BeTrue();
        delivery.Status.Should().Be(Delivery.Delivered);
    }
}
