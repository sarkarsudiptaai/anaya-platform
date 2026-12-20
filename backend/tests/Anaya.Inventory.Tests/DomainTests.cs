using Anaya.Inventory.Domain;
using FluentAssertions;
using Xunit;

namespace Anaya.Inventory.Tests;

/// <summary>
/// Domain tests for the Inventory service: every factory's validation cases,
/// the Id fix (every factory assigns a non-empty Guid; two creates give
/// distinct ids — the Catalog v1 Guid.Empty outbox bug must not recur), the
/// ATP formula, and the bucket guards that enforce Gate G1 (negative stock
/// disallowed). No database needed.
///
/// NOTE: StockBalance.AvailableQty is a database-generated column — the
/// domain methods never assign it, so in memory it stays 0. These tests
/// assert the Available() method, which mirrors the generated column's
/// formula; the column itself is proven by the database-gated tests.
/// </summary>
public sealed class DomainTests
{
    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.UtcNow);

    // ------------------------------------------------------------------
    // Id fix: every factory assigns a non-empty Guid, distinct per create.
    // ------------------------------------------------------------------

    [Fact]
    public void EveryFactory_AssignsNonEmptyDistinctIds()
    {
        var skuId = Guid.NewGuid();
        var storeId = Guid.NewGuid();

        var batch1 = Batch.Create(skuId, "B-001", null, null).Value!;
        var batch2 = Batch.Create(skuId, "B-002", null, null).Value!;
        batch1.Id.Should().NotBe(Guid.Empty);
        batch1.Id.Should().NotBe(batch2.Id);

        var ledger1 = InventoryLedger.Create(skuId, storeId, "GRN", Guid.NewGuid(), "GRN-1",
            InventoryLedger.In, 10m, null, null, null).Value!;
        var ledger2 = InventoryLedger.Create(skuId, storeId, "GRN", Guid.NewGuid(), "GRN-2",
            InventoryLedger.In, 10m, null, null, null).Value!;
        ledger1.Id.Should().NotBe(Guid.Empty);
        ledger1.Id.Should().NotBe(ledger2.Id);

        var balance1 = StockBalance.Create(skuId, storeId).Value!;
        var balance2 = StockBalance.Create(skuId, Guid.NewGuid()).Value!;
        balance1.Id.Should().NotBe(Guid.Empty);
        balance1.Id.Should().NotBe(balance2.Id);

        var reservation1 = StockReservation.Create(skuId, storeId, StockReservation.Pos,
            Guid.NewGuid(), 1m, null).Value!;
        var reservation2 = StockReservation.Create(skuId, storeId, StockReservation.Pos,
            Guid.NewGuid(), 1m, null).Value!;
        reservation1.Id.Should().NotBe(Guid.Empty);
        reservation1.Id.Should().NotBe(reservation2.Id);

        var allocation1 = StockAllocation.Create(skuId, storeId, Guid.NewGuid(), null, 1m, null).Value!;
        var allocation2 = StockAllocation.Create(skuId, storeId, Guid.NewGuid(), null, 1m, null).Value!;
        allocation1.Id.Should().NotBe(Guid.Empty);
        allocation1.Id.Should().NotBe(allocation2.Id);

        var adjustment1 = StockAdjustment.Create(skuId, storeId, 1m, "DAMAGE").Value!;
        var adjustment2 = StockAdjustment.Create(skuId, storeId, 1m, "DAMAGE").Value!;
        adjustment1.Id.Should().NotBe(Guid.Empty);
        adjustment1.Id.Should().NotBe(adjustment2.Id);

        var count1 = CycleCount.Create(storeId, Today, null).Value!;
        var count2 = CycleCount.Create(storeId, Today, null).Value!;
        count1.Id.Should().NotBe(Guid.Empty);
        count1.Id.Should().NotBe(count2.Id);

        var line1 = CycleCountLine.Create(count1.Id, skuId, 10m, 10m).Value!;
        var line2 = CycleCountLine.Create(count1.Id, skuId, 10m, 10m).Value!;
        line1.Id.Should().NotBe(Guid.Empty);
        line1.Id.Should().NotBe(line2.Id);

        var reason1 = ReasonCode.Create("RC-001", ReasonCode.Adjustment, null).Value!;
        var reason2 = ReasonCode.Create("RC-002", ReasonCode.Adjustment, null).Value!;
        reason1.Id.Should().NotBe(Guid.Empty);
        reason1.Id.Should().NotBe(reason2.Id);
    }

    // ------------------------------------------------------------------
    // ATP: Physical − Reserved − Allocated − Quarantined.
    // ------------------------------------------------------------------

    [Fact]
    public void Available_WorkedExample_28Minus5Minus3Minus2_Is18()
    {
        // The R3 worked example: Colgate 28 − 5 − 3 − 2 = Available 18.
        var balance = StockBalance.Create(Guid.NewGuid(), Guid.NewGuid()).Value!;
        balance.Receive(28m).IsSuccess.Should().BeTrue();
        balance.Reserve(5m).IsSuccess.Should().BeTrue();
        balance.Allocate(3m).IsSuccess.Should().BeTrue();
        balance.Quarantine(2m).IsSuccess.Should().BeTrue();

        balance.Available().Should().Be(18m);
        balance.PhysicalQty.Should().Be(28m);
        balance.ReservedQty.Should().Be(5m);
        balance.AllocatedQty.Should().Be(3m);
        balance.QuarantinedQty.Should().Be(2m);
    }

    [Fact]
    public void Available_EmptyBalance_IsZero()
    {
        var balance = StockBalance.Create(Guid.NewGuid(), Guid.NewGuid()).Value!;

        balance.Available().Should().Be(0m);
        balance.PhysicalQty.Should().Be(0m);
    }

    [Fact]
    public void Available_HoldsDoNotMovePhysicalStock()
    {
        var balance = StockBalance.Create(Guid.NewGuid(), Guid.NewGuid()).Value!;
        balance.Receive(10m).IsSuccess.Should().BeTrue();
        balance.Reserve(4m).IsSuccess.Should().BeTrue();

        // A hold changes the buckets, never the ledger/physical quantity.
        balance.PhysicalQty.Should().Be(10m);
        balance.Available().Should().Be(6m);
    }

    // ------------------------------------------------------------------
    // Batch.
    // ------------------------------------------------------------------

    [Fact]
    public void Batch_Create_Succeeds_ActiveWithTrimmedCode()
    {
        var result = Batch.Create(Guid.NewGuid(), "  B-001  ",
            new DateOnly(2026, 1, 1), new DateOnly(2027, 1, 1));

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(Batch.Active);
        result.Value.BatchCode.Should().Be("B-001");
    }

    [Fact]
    public void Batch_Create_EmptySkuId_Fails()
    {
        Batch.Create(Guid.Empty, "B-001", null, null)
            .IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Batch_Create_EmptyBatchCode_Fails()
    {
        Batch.Create(Guid.NewGuid(), "   ", null, null)
            .IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Batch_Create_ExpiryBeforeManufacturing_Fails()
    {
        Batch.Create(Guid.NewGuid(), "B-001",
                new DateOnly(2026, 6, 1), new DateOnly(2026, 1, 1))
            .IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Batch_MarkStatus_ToExpired_Succeeds()
    {
        var batch = Batch.Create(Guid.NewGuid(), "B-001", null, null).Value!;

        batch.MarkStatus(Batch.Expired).IsSuccess.Should().BeTrue();
        batch.Status.Should().Be(Batch.Expired);
    }

    [Fact]
    public void Batch_MarkStatus_EndStatesAreTerminal()
    {
        var batch = Batch.Create(Guid.NewGuid(), "B-001", null, null).Value!;
        batch.MarkStatus(Batch.Recalled).IsSuccess.Should().BeTrue();

        batch.MarkStatus(Batch.Expired).IsFailure.Should().BeTrue();
        batch.MarkStatus(Batch.Disposed).IsFailure.Should().BeTrue();
        batch.Status.Should().Be(Batch.Recalled);
    }

    [Fact]
    public void Batch_MarkStatus_ToActiveOrUnknown_Fails()
    {
        var batch = Batch.Create(Guid.NewGuid(), "B-001", null, null).Value!;

        batch.MarkStatus(Batch.Active).IsFailure.Should().BeTrue();
        batch.MarkStatus("BOGUS").IsFailure.Should().BeTrue();
        batch.Status.Should().Be(Batch.Active);
    }

    // ------------------------------------------------------------------
    // InventoryLedger.
    // ------------------------------------------------------------------

    [Fact]
    public void Ledger_Create_Succeeds()
    {
        var result = InventoryLedger.Create(Guid.NewGuid(), Guid.NewGuid(), "GRN",
            Guid.NewGuid(), "GRN-1001", InventoryLedger.In, 10m, null, null, "key-1");

        result.IsSuccess.Should().BeTrue();
        result.Value!.MovementType.Should().Be(InventoryLedger.In);
        result.Value.Qty.Should().Be(10m);
        result.Value.IdempotencyKey.Should().Be("key-1");
    }

    [Fact]
    public void Ledger_Create_EmptySkuOrStoreOrDocument_Fails()
    {
        var sku = Guid.NewGuid();
        var store = Guid.NewGuid();
        var doc = Guid.NewGuid();

        InventoryLedger.Create(Guid.Empty, store, "GRN", doc, null,
            InventoryLedger.In, 1m, null, null, null).IsFailure.Should().BeTrue();
        InventoryLedger.Create(sku, Guid.Empty, "GRN", doc, null,
            InventoryLedger.In, 1m, null, null, null).IsFailure.Should().BeTrue();
        InventoryLedger.Create(sku, store, "  ", doc, null,
            InventoryLedger.In, 1m, null, null, null).IsFailure.Should().BeTrue();
        InventoryLedger.Create(sku, store, "GRN", Guid.Empty, null,
            InventoryLedger.In, 1m, null, null, null).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Ledger_Create_BadMovementType_Fails()
    {
        InventoryLedger.Create(Guid.NewGuid(), Guid.NewGuid(), "GRN", Guid.NewGuid(),
                null, "SALE", 1m, null, null, null)
            .IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Ledger_Create_ZeroOrNegativeQty_Fails_DirectionComesFromMovementType()
    {
        InventoryLedger.Create(Guid.NewGuid(), Guid.NewGuid(), "GRN", Guid.NewGuid(),
                null, InventoryLedger.In, 0m, null, null, null)
            .IsFailure.Should().BeTrue();
        InventoryLedger.Create(Guid.NewGuid(), Guid.NewGuid(), "GRN", Guid.NewGuid(),
                null, InventoryLedger.Out, -5m, null, null, null)
            .IsFailure.Should().BeTrue();
    }

    // ------------------------------------------------------------------
    // StockBalance buckets and guards (Gate G1: negative stock disallowed).
    // ------------------------------------------------------------------

    [Fact]
    public void Balance_Create_EmptySkuOrStore_Fails()
    {
        StockBalance.Create(Guid.Empty, Guid.NewGuid()).IsFailure.Should().BeTrue();
        StockBalance.Create(Guid.NewGuid(), Guid.Empty).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Balance_Receive_ZeroOrNegative_Fails()
    {
        var balance = StockBalance.Create(Guid.NewGuid(), Guid.NewGuid()).Value!;

        balance.Receive(0m).IsFailure.Should().BeTrue();
        balance.Receive(-1m).IsFailure.Should().BeTrue();
        balance.PhysicalQty.Should().Be(0m);
    }

    [Fact]
    public void Balance_Issue_MoreThanAvailable_Fails_AndCannotBreakHolds()
    {
        var balance = StockBalance.Create(Guid.NewGuid(), Guid.NewGuid()).Value!;
        balance.Receive(28m).IsSuccess.Should().BeTrue();
        balance.Reserve(5m).IsSuccess.Should().BeTrue();

        // Available is 23; 24 would take reserved stock.
        balance.Issue(24m).IsFailure.Should().BeTrue();
        balance.PhysicalQty.Should().Be(28m);
        balance.ReservedQty.Should().Be(5m);

        balance.Issue(23m).IsSuccess.Should().BeTrue();
        balance.PhysicalQty.Should().Be(5m);
        balance.ReservedQty.Should().Be(5m);
    }

    [Fact]
    public void Balance_Issue_ZeroOrNegative_Fails()
    {
        var balance = StockBalance.Create(Guid.NewGuid(), Guid.NewGuid()).Value!;
        balance.Receive(10m).IsSuccess.Should().BeTrue();

        balance.Issue(0m).IsFailure.Should().BeTrue();
        balance.Issue(-2m).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Balance_Adjust_Zero_Fails_AndNegativeBelowZero_Fails()
    {
        var balance = StockBalance.Create(Guid.NewGuid(), Guid.NewGuid()).Value!;
        balance.Receive(10m).IsSuccess.Should().BeTrue();

        balance.Adjust(0m).IsFailure.Should().BeTrue();
        balance.Adjust(-11m).IsFailure.Should().BeTrue();
        balance.PhysicalQty.Should().Be(10m);

        balance.Adjust(-10m).IsSuccess.Should().BeTrue();
        balance.PhysicalQty.Should().Be(0m);
    }

    [Fact]
    public void Balance_Adjust_Positive_AddsStock()
    {
        var balance = StockBalance.Create(Guid.NewGuid(), Guid.NewGuid()).Value!;

        balance.Adjust(7m).IsSuccess.Should().BeTrue();
        balance.PhysicalQty.Should().Be(7m);
    }

    [Fact]
    public void Balance_Reserve_MoreThanAvailable_Fails()
    {
        var balance = StockBalance.Create(Guid.NewGuid(), Guid.NewGuid()).Value!;
        balance.Receive(10m).IsSuccess.Should().BeTrue();

        balance.Reserve(11m).IsFailure.Should().BeTrue();
        balance.ReservedQty.Should().Be(0m);
    }

    [Fact]
    public void Balance_ReleaseReserved_MoreThanReserved_Fails()
    {
        var balance = StockBalance.Create(Guid.NewGuid(), Guid.NewGuid()).Value!;
        balance.Receive(10m).IsSuccess.Should().BeTrue();
        balance.Reserve(4m).IsSuccess.Should().BeTrue();

        balance.ReleaseReserved(5m).IsFailure.Should().BeTrue();
        balance.ReleaseReserved(4m).IsSuccess.Should().BeTrue();
        balance.ReservedQty.Should().Be(0m);
        balance.Available().Should().Be(10m);
    }

    [Fact]
    public void Balance_ConsumeReserved_LiftsHoldAndRemovesStockPhysically()
    {
        var balance = StockBalance.Create(Guid.NewGuid(), Guid.NewGuid()).Value!;
        balance.Receive(10m).IsSuccess.Should().BeTrue();
        balance.Reserve(4m).IsSuccess.Should().BeTrue();

        balance.ConsumeReserved(4m).IsSuccess.Should().BeTrue();
        balance.ReservedQty.Should().Be(0m);
        balance.PhysicalQty.Should().Be(6m);
        balance.Available().Should().Be(6m);

        balance.ConsumeReserved(1m).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Balance_Allocate_And_CompleteAllocated()
    {
        var balance = StockBalance.Create(Guid.NewGuid(), Guid.NewGuid()).Value!;
        balance.Receive(10m).IsSuccess.Should().BeTrue();

        balance.Allocate(11m).IsFailure.Should().BeTrue();
        balance.Allocate(3m).IsSuccess.Should().BeTrue();
        balance.AllocatedQty.Should().Be(3m);

        balance.ReleaseAllocated(4m).IsFailure.Should().BeTrue();
        balance.CompleteAllocated(3m).IsSuccess.Should().BeTrue();
        balance.AllocatedQty.Should().Be(0m);
        balance.PhysicalQty.Should().Be(7m);
    }

    [Fact]
    public void Balance_Quarantine_And_DisposeQuarantined()
    {
        var balance = StockBalance.Create(Guid.NewGuid(), Guid.NewGuid()).Value!;
        balance.Receive(10m).IsSuccess.Should().BeTrue();

        balance.Quarantine(11m).IsFailure.Should().BeTrue();
        balance.Quarantine(2m).IsSuccess.Should().BeTrue();
        balance.QuarantinedQty.Should().Be(2m);
        balance.Available().Should().Be(8m);

        balance.DisposeQuarantined(3m).IsFailure.Should().BeTrue();
        balance.DisposeQuarantined(2m).IsSuccess.Should().BeTrue();
        balance.QuarantinedQty.Should().Be(0m);
        balance.PhysicalQty.Should().Be(8m);

        // Release path: quarantine again, then release back to available.
        balance.Quarantine(2m).IsSuccess.Should().BeTrue();
        balance.ReleaseQuarantined(2m).IsSuccess.Should().BeTrue();
        balance.QuarantinedQty.Should().Be(0m);
        balance.PhysicalQty.Should().Be(8m);
        balance.Available().Should().Be(8m);
    }

    [Fact]
    public void Balance_BucketGuards_ZeroQty_Fails()
    {
        var balance = StockBalance.Create(Guid.NewGuid(), Guid.NewGuid()).Value!;
        balance.Receive(10m).IsSuccess.Should().BeTrue();

        balance.Reserve(0m).IsFailure.Should().BeTrue();
        balance.Allocate(0m).IsFailure.Should().BeTrue();
        balance.Quarantine(0m).IsFailure.Should().BeTrue();
        balance.ReleaseReserved(0m).IsFailure.Should().BeTrue();
        balance.ReleaseAllocated(0m).IsFailure.Should().BeTrue();
        balance.ReleaseQuarantined(0m).IsFailure.Should().BeTrue();
        balance.ConsumeReserved(0m).IsFailure.Should().BeTrue();
        balance.CompleteAllocated(0m).IsFailure.Should().BeTrue();
        balance.DisposeQuarantined(0m).IsFailure.Should().BeTrue();
    }

    // ------------------------------------------------------------------
    // StockReservation.
    // ------------------------------------------------------------------

    [Fact]
    public void Reservation_Create_Succeeds_Active()
    {
        var result = StockReservation.Create(Guid.NewGuid(), Guid.NewGuid(),
            StockReservation.B2B, Guid.NewGuid(), 3m,
            DateTimeOffset.UtcNow.AddHours(2));

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(StockReservation.Active);
        result.Value.SourceType.Should().Be(StockReservation.B2B);
    }

    [Fact]
    public void Reservation_Create_BadSourceType_Fails()
    {
        StockReservation.Create(Guid.NewGuid(), Guid.NewGuid(), "WEB",
                Guid.NewGuid(), 1m, null)
            .IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Reservation_Create_EmptyIdsOrZeroQty_Fails()
    {
        StockReservation.Create(Guid.Empty, Guid.NewGuid(), StockReservation.Pos,
            Guid.NewGuid(), 1m, null).IsFailure.Should().BeTrue();
        StockReservation.Create(Guid.NewGuid(), Guid.Empty, StockReservation.Pos,
            Guid.NewGuid(), 1m, null).IsFailure.Should().BeTrue();
        StockReservation.Create(Guid.NewGuid(), Guid.NewGuid(), StockReservation.Pos,
            Guid.Empty, 1m, null).IsFailure.Should().BeTrue();
        StockReservation.Create(Guid.NewGuid(), Guid.NewGuid(), StockReservation.Pos,
            Guid.NewGuid(), 0m, null).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Reservation_Create_ExpiryInPast_Fails()
    {
        StockReservation.Create(Guid.NewGuid(), Guid.NewGuid(), StockReservation.Pos,
                Guid.NewGuid(), 1m, DateTimeOffset.UtcNow.AddHours(-1))
            .IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Reservation_Release_ThenConsume_Fails_TerminalStates()
    {
        var reservation = StockReservation.Create(Guid.NewGuid(), Guid.NewGuid(),
            StockReservation.Pos, Guid.NewGuid(), 1m, null).Value!;

        reservation.Release().IsSuccess.Should().BeTrue();
        reservation.Status.Should().Be(StockReservation.Released);
        reservation.Consume().IsFailure.Should().BeTrue();
        reservation.Expire().IsFailure.Should().BeTrue();
        reservation.Release().IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Reservation_Consume_ThenRelease_Fails()
    {
        var reservation = StockReservation.Create(Guid.NewGuid(), Guid.NewGuid(),
            StockReservation.Oms, Guid.NewGuid(), 1m, null).Value!;

        reservation.Consume().IsSuccess.Should().BeTrue();
        reservation.Status.Should().Be(StockReservation.Consumed);
        reservation.Release().IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Reservation_ConsumePartial_Accumulates_UntilExhausted()
    {
        var reservation = StockReservation.Create(Guid.NewGuid(), Guid.NewGuid(),
            StockReservation.B2B, Guid.NewGuid(), 10m, null).Value!;

        reservation.ConsumePartial(4m).IsSuccess.Should().BeTrue();
        reservation.Status.Should().Be(StockReservation.Active);
        reservation.Qty.Should().Be(10m);
        reservation.QtyConsumed.Should().Be(4m);
        reservation.RemainingQty.Should().Be(6m);

        reservation.ConsumePartial(7m).IsFailure.Should().BeTrue(); // over remaining
        reservation.ConsumePartial(0m).IsFailure.Should().BeTrue();
        reservation.QtyConsumed.Should().Be(4m); // failures mutate nothing

        reservation.ConsumePartial(6m).IsSuccess.Should().BeTrue();
        reservation.Status.Should().Be(StockReservation.Consumed);
        reservation.RemainingQty.Should().Be(0m);
        reservation.ConsumePartial(1m).IsFailure.Should().BeTrue();
        reservation.Release().IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Reservation_Expire_ThenRelease_Fails()
    {
        var reservation = StockReservation.Create(Guid.NewGuid(), Guid.NewGuid(),
            StockReservation.Pos, Guid.NewGuid(), 1m, null).Value!;

        reservation.Expire().IsSuccess.Should().BeTrue();
        reservation.Status.Should().Be(StockReservation.Expired);
        reservation.Release().IsFailure.Should().BeTrue();
    }

    // ------------------------------------------------------------------
    // StockAllocation.
    // ------------------------------------------------------------------

    [Fact]
    public void Allocation_Create_Succeeds_Draft()
    {
        var result = StockAllocation.Create(Guid.NewGuid(), Guid.NewGuid(),
            Guid.NewGuid(), "B2B", 5m, "ATP-04");

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(StockAllocation.Draft);
        result.Value.AtpRuleRef.Should().Be("ATP-04");
    }

    [Fact]
    public void Allocation_Create_SameStore_Fails_AndEmptyIdsOrZeroQty_Fail()
    {
        var store = Guid.NewGuid();
        StockAllocation.Create(Guid.NewGuid(), store, store, null, 1m, null)
            .IsFailure.Should().BeTrue();
        StockAllocation.Create(Guid.Empty, Guid.NewGuid(), Guid.NewGuid(), null, 1m, null)
            .IsFailure.Should().BeTrue();
        StockAllocation.Create(Guid.NewGuid(), Guid.Empty, Guid.NewGuid(), null, 1m, null)
            .IsFailure.Should().BeTrue();
        StockAllocation.Create(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), null, 0m, null)
            .IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Allocation_Approve_Complete_Cancel_Lifecycle()
    {
        var allocation = StockAllocation.Create(Guid.NewGuid(), Guid.NewGuid(),
            Guid.NewGuid(), null, 5m, null).Value!;

        allocation.Complete().IsFailure.Should().BeTrue();
        allocation.Approve().IsSuccess.Should().BeTrue();
        allocation.Approve().IsFailure.Should().BeTrue();
        allocation.Complete().IsSuccess.Should().BeTrue();
        allocation.Status.Should().Be(StockAllocation.Dispatched); // Slice 8: complete = dispatch
        allocation.Cancel().IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Allocation_ChannelEarmark_CannotComplete_ButCanCancel()
    {
        var allocation = StockAllocation.Create(Guid.NewGuid(), Guid.NewGuid(),
            null, "OMS", 5m, null).Value!;

        allocation.Approve().IsSuccess.Should().BeTrue();
        allocation.Complete().IsFailure.Should().BeTrue();
        allocation.Status.Should().Be(StockAllocation.Approved);
        allocation.Cancel().IsSuccess.Should().BeTrue();
        allocation.Status.Should().Be(StockAllocation.Cancelled);
    }

    [Fact]
    public void Allocation_Cancel_FromDraft_Succeeds()
    {
        var allocation = StockAllocation.Create(Guid.NewGuid(), Guid.NewGuid(),
            Guid.NewGuid(), null, 5m, null).Value!;

        allocation.Cancel().IsSuccess.Should().BeTrue();
        allocation.Status.Should().Be(StockAllocation.Cancelled);
    }

    // ------------------------------------------------------------------
    // StockAdjustment.
    // ------------------------------------------------------------------

    [Fact]
    public void Adjustment_Create_Succeeds_Draft()
    {
        var result = StockAdjustment.Create(Guid.NewGuid(), Guid.NewGuid(), -2m, "DAMAGE");

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(StockAdjustment.Draft);
        result.Value.QtyDelta.Should().Be(-2m);
    }

    [Fact]
    public void Adjustment_Create_ZeroDeltaOrEmptyReason_Fails()
    {
        StockAdjustment.Create(Guid.NewGuid(), Guid.NewGuid(), 0m, "DAMAGE")
            .IsFailure.Should().BeTrue();
        StockAdjustment.Create(Guid.NewGuid(), Guid.NewGuid(), 1m, "   ")
            .IsFailure.Should().BeTrue();
        StockAdjustment.Create(Guid.Empty, Guid.NewGuid(), 1m, "DAMAGE")
            .IsFailure.Should().BeTrue();
        StockAdjustment.Create(Guid.NewGuid(), Guid.Empty, 1m, "DAMAGE")
            .IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Adjustment_Submit_Approve_Post_Lifecycle()
    {
        var adjustment = StockAdjustment.Create(Guid.NewGuid(), Guid.NewGuid(), 3m, "DAMAGE").Value!;

        adjustment.Approve(Guid.NewGuid()).IsFailure.Should().BeTrue();
        adjustment.Post().IsFailure.Should().BeTrue();
        adjustment.SubmitForApproval().IsSuccess.Should().BeTrue();
        adjustment.Status.Should().Be(StockAdjustment.PendingApproval);
        adjustment.SubmitForApproval().IsFailure.Should().BeTrue();

        adjustment.Approve(Guid.Empty).IsFailure.Should().BeTrue();
        adjustment.Approve(Guid.NewGuid()).IsSuccess.Should().BeTrue();
        adjustment.Status.Should().Be(StockAdjustment.Approved);
        adjustment.Post().IsSuccess.Should().BeTrue();
        adjustment.Status.Should().Be(StockAdjustment.Posted);
    }

    [Fact]
    public void Adjustment_Reject_FromPendingApproval()
    {
        var adjustment = StockAdjustment.Create(Guid.NewGuid(), Guid.NewGuid(), -1m, "DAMAGE").Value!;

        adjustment.Reject().IsFailure.Should().BeTrue();
        adjustment.SubmitForApproval().IsSuccess.Should().BeTrue();
        adjustment.Reject().IsSuccess.Should().BeTrue();
        adjustment.Status.Should().Be(StockAdjustment.Rejected);
        adjustment.Approve(Guid.NewGuid()).IsFailure.Should().BeTrue();
    }

    // ------------------------------------------------------------------
    // CycleCount and CycleCountLine.
    // ------------------------------------------------------------------

    [Fact]
    public void CycleCount_Create_Succeeds_Draft()
    {
        var result = CycleCount.Create(Guid.NewGuid(), Today, Guid.NewGuid());

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(CycleCount.Draft);
        result.Value.CountDate.Should().Be(Today);
    }

    [Fact]
    public void CycleCount_Create_EmptyStore_Fails()
    {
        CycleCount.Create(Guid.Empty, Today, null).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void CycleCount_Start_Complete_Post_Lifecycle()
    {
        var count = CycleCount.Create(Guid.NewGuid(), Today, null).Value!;

        count.Complete().IsFailure.Should().BeTrue();
        count.Post().IsFailure.Should().BeTrue();
        count.Start().IsSuccess.Should().BeTrue();
        count.Start().IsFailure.Should().BeTrue();
        count.Complete().IsSuccess.Should().BeTrue();
        count.Status.Should().Be(CycleCount.Completed);
        count.Post().IsSuccess.Should().BeTrue();
        count.Status.Should().Be(CycleCount.Posted);
        count.Start().IsFailure.Should().BeTrue();
    }

    [Fact]
    public void CycleCountLine_Create_Succeeds_And_Recount()
    {
        var result = CycleCountLine.Create(Guid.NewGuid(), Guid.NewGuid(), 10m, 9m);

        result.IsSuccess.Should().BeTrue();
        result.Value!.SystemQty.Should().Be(10m);
        result.Value.CountedQty.Should().Be(9m);

        result.Value.Recount(10m).IsSuccess.Should().BeTrue();
        result.Value.CountedQty.Should().Be(10m);
    }

    [Fact]
    public void CycleCountLine_Create_NegativeQty_Fails_And_RecountNegative_Fails()
    {
        CycleCountLine.Create(Guid.NewGuid(), Guid.NewGuid(), -1m, 0m)
            .IsFailure.Should().BeTrue();
        CycleCountLine.Create(Guid.NewGuid(), Guid.NewGuid(), 0m, -1m)
            .IsFailure.Should().BeTrue();
        CycleCountLine.Create(Guid.Empty, Guid.NewGuid(), 0m, 0m)
            .IsFailure.Should().BeTrue();
        CycleCountLine.Create(Guid.NewGuid(), Guid.Empty, 0m, 0m)
            .IsFailure.Should().BeTrue();

        var line = CycleCountLine.Create(Guid.NewGuid(), Guid.NewGuid(), 10m, 10m).Value!;
        line.Recount(-1m).IsFailure.Should().BeTrue();
        line.CountedQty.Should().Be(10m);
    }

    // ------------------------------------------------------------------
    // ReasonCode.
    // ------------------------------------------------------------------

    [Fact]
    public void ReasonCode_Create_Succeeds_CodeTrimmed()
    {
        var result = ReasonCode.Create("  RC-DMG-01  ", ReasonCode.Damage, "Damaged in transit");

        result.IsSuccess.Should().BeTrue();
        result.Value!.Code.Should().Be("RC-DMG-01");
        result.Value.Category.Should().Be(ReasonCode.Damage);
    }

    [Fact]
    public void ReasonCode_Create_EmptyCodeOrBadCategory_Fails()
    {
        ReasonCode.Create("   ", ReasonCode.Adjustment, null).IsFailure.Should().BeTrue();
        ReasonCode.Create("RC-1", "UNKNOWN", null).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void ReasonCode_UpdateDescription_Succeeds()
    {
        var reason = ReasonCode.Create("RC-1", ReasonCode.Return, "old").Value!;

        reason.UpdateDescription("new").IsSuccess.Should().BeTrue();
        reason.Description.Should().Be("new");
        reason.Code.Should().Be("RC-1");
        reason.Category.Should().Be(ReasonCode.Return);
    }
}
