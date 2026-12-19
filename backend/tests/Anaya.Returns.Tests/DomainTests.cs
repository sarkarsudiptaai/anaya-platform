using Anaya.Returns.Domain;
using FluentAssertions;
using Xunit;

namespace Anaya.Returns.Tests;

/// <summary>
/// Domain tests for the Returns service: every factory's validation cases,
/// the Id fix (every factory assigns a non-empty Guid; two creates give
/// distinct ids — the Catalog v1 Guid.Empty outbox bug must not recur), and
/// the lifecycle transitions (return RECEIVED → UNDER_INSPECTION → one of
/// RESTOCKED / EXCHANGED / REFUNDED / DISPOSED → CLOSED; refund PENDING →
/// APPROVED → PROCESSED, FAILED from PENDING or APPROVED; line inspection
/// accounting restocked + disposed ≤ returned). No database needed. Returns
/// owns the return document — it never moves stock itself; Inventory posts
/// the stock back when it receives the outcome events carrying the lines.
/// </summary>
public sealed class DomainTests
{
    private static readonly Guid SourceId = Guid.NewGuid();
    private static readonly Guid StoreId = Guid.NewGuid();
    private static readonly Guid CustomerId = Guid.NewGuid();
    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.UtcNow);

    // ------------------------------------------------------------------
    // Id fix: every factory assigns a non-empty Guid, distinct per create.
    // ------------------------------------------------------------------

    [Fact]
    public void EveryFactory_AssignsNonEmptyDistinctIds()
    {
        var return1 = Return.Create("RET-1", Return.SourcePosSale, SourceId, StoreId, null,
            "DAMAGED", Today, "key-1").Value!;
        var return2 = Return.Create("RET-2", Return.SourcePosSale, SourceId, StoreId, null,
            "DAMAGED", Today, "key-2").Value!;
        return1.Id.Should().NotBe(Guid.Empty);
        return1.Id.Should().NotBe(return2.Id);

        var line1 = ReturnLine.Create(return1.Id, Guid.NewGuid(), 1m, ReturnLine.Good).Value!;
        var line2 = ReturnLine.Create(return1.Id, Guid.NewGuid(), 1m, ReturnLine.Good).Value!;
        line1.Id.Should().NotBe(Guid.Empty);
        line1.Id.Should().NotBe(line2.Id);

        var inspection1 = Inspection.Create(return1.Id, Guid.NewGuid(), Inspection.Restock, null).Value!;
        var inspection2 = Inspection.Create(return1.Id, Guid.NewGuid(), Inspection.Restock, null).Value!;
        inspection1.Id.Should().NotBe(Guid.Empty);
        inspection1.Id.Should().NotBe(inspection2.Id);

        var refund1 = Refund.Create(return1.Id, 100m, Refund.Cash).Value!;
        var refund2 = Refund.Create(return1.Id, 100m, Refund.Cash).Value!;
        refund1.Id.Should().NotBe(Guid.Empty);
        refund1.Id.Should().NotBe(refund2.Id);

        var exchange1 = Exchange.Create(return1.Id, Guid.NewGuid(), 1m, 0m).Value!;
        var exchange2 = Exchange.Create(return1.Id, Guid.NewGuid(), 1m, 0m).Value!;
        exchange1.Id.Should().NotBe(Guid.Empty);
        exchange1.Id.Should().NotBe(exchange2.Id);
    }

    // ------------------------------------------------------------------
    // Return.
    // ------------------------------------------------------------------

    [Fact]
    public void Return_Create_Valid_StartsReceived_TrimsFields()
    {
        var ret = Return.Create("  RET-1  ", Return.SourcePosSale, SourceId, StoreId,
            CustomerId, "  DAMAGED  ", Today, "  key-1  ").Value!;

        ret.Status.Should().Be(Return.Received);
        ret.ReturnNumber.Should().Be("RET-1");
        ret.ReasonCode.Should().Be("DAMAGED");
        ret.IdempotencyKey.Should().Be("key-1");
        ret.SourceType.Should().Be(Return.SourcePosSale);
        ret.StoreId.Should().Be(StoreId);
        ret.CustomerId.Should().Be(CustomerId);
        ret.ReturnDate.Should().Be(Today);
    }

    [Fact]
    public void Return_Create_EmptyNumber_Fails()
    {
        Return.Create("", Return.SourcePosSale, SourceId, StoreId, null, "DAMAGED", Today, "key-1")
            .IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Return_Create_BadSourceType_Fails()
    {
        Return.Create("RET-1", "WEB", SourceId, StoreId, null, "DAMAGED", Today, "key-1")
            .IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Return_Create_OrderSource_Valid()
    {
        var ret = Return.Create("RET-1", Return.SourceOrder, SourceId, StoreId, null,
            "WRONG_ITEM", Today, "key-1").Value!;

        ret.SourceType.Should().Be(Return.SourceOrder);
    }

    [Fact]
    public void Return_Create_EmptySourceId_Fails()
    {
        Return.Create("RET-1", Return.SourcePosSale, Guid.Empty, StoreId, null, "DAMAGED", Today, "key-1")
            .IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Return_Create_EmptyStoreId_Fails()
    {
        Return.Create("RET-1", Return.SourcePosSale, SourceId, Guid.Empty, null, "DAMAGED", Today, "key-1")
            .IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Return_Create_MissingStoreId_Fails()
    {
        // Required at receipt since 2026-12-19 (integration pass §7.2(a)):
        // the goods are physically in exactly one store.
        Return.Create("RET-1", Return.SourcePosSale, SourceId, null, null, "DAMAGED", Today, "key-1")
            .IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Return_Create_EmptyCustomerId_WhenGiven_Fails()
    {
        Return.Create("RET-1", Return.SourcePosSale, SourceId, StoreId, Guid.Empty, "DAMAGED", Today, "key-1")
            .IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Return_Create_EmptyReasonCode_Fails()
    {
        Return.Create("RET-1", Return.SourcePosSale, SourceId, StoreId, null, "", Today, "key-1")
            .IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Return_Create_DefaultDate_Fails()
    {
        Return.Create("RET-1", Return.SourcePosSale, SourceId, StoreId, null, "DAMAGED", default, "key-1")
            .IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Return_Create_EmptyIdempotencyKey_Fails()
    {
        Return.Create("RET-1", Return.SourcePosSale, SourceId, StoreId, null, "DAMAGED", Today, "")
            .IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Return_StartInspection_FromReceived_Succeeds()
    {
        var ret = ValidReturn();

        ret.StartInspection().IsSuccess.Should().BeTrue();

        ret.Status.Should().Be(Return.UnderInspection);
    }

    [Fact]
    public void Return_StartInspection_Twice_Fails()
    {
        var ret = ValidReturn();
        ret.StartInspection();

        ret.StartInspection().IsFailure.Should().BeTrue();
        ret.Status.Should().Be(Return.UnderInspection);
    }

    [Fact]
    public void Return_MarkRestocked_FromUnderInspection_Succeeds()
    {
        var ret = UnderInspectionReturn();

        ret.MarkRestocked().IsSuccess.Should().BeTrue();

        ret.Status.Should().Be(Return.Restocked);
    }

    [Fact]
    public void Return_MarkRestocked_FromReceived_Fails()
    {
        var ret = ValidReturn();

        ret.MarkRestocked().IsFailure.Should().BeTrue();
        ret.Status.Should().Be(Return.Received);
    }

    [Fact]
    public void Return_MarkDisposed_FromUnderInspection_Succeeds()
    {
        var ret = UnderInspectionReturn();

        ret.MarkDisposed().IsSuccess.Should().BeTrue();

        ret.Status.Should().Be(Return.Disposed);
    }

    [Fact]
    public void Return_MarkDisposed_FromReceived_Fails()
    {
        var ret = ValidReturn();

        ret.MarkDisposed().IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Return_MarkExchanged_FromUnderInspection_Succeeds()
    {
        var ret = UnderInspectionReturn();

        ret.MarkExchanged().IsSuccess.Should().BeTrue();

        ret.Status.Should().Be(Return.Exchanged);
    }

    [Fact]
    public void Return_MarkRefunded_FromUnderInspection_Succeeds()
    {
        var ret = UnderInspectionReturn();

        ret.MarkRefunded().IsSuccess.Should().BeTrue();

        ret.Status.Should().Be(Return.Refunded);
    }

    [Fact]
    public void Return_SecondOutcome_Fails_SingleOutcomeModel()
    {
        var ret = UnderInspectionReturn();
        ret.MarkRestocked();

        ret.MarkDisposed().IsFailure.Should().BeTrue();
        ret.MarkExchanged().IsFailure.Should().BeTrue();
        ret.MarkRefunded().IsFailure.Should().BeTrue();
        ret.Status.Should().Be(Return.Restocked);
    }

    [Fact]
    public void Return_Close_FromEachOutcome_Succeeds()
    {
        foreach (var mark in new Func<Return, Anaya.Shared.Kernel.Result>[]
                 {
                     r => r.MarkRestocked(), r => r.MarkDisposed(),
                     r => r.MarkExchanged(), r => r.MarkRefunded(),
                 })
        {
            var ret = UnderInspectionReturn();
            mark(ret).IsSuccess.Should().BeTrue();

            ret.Close().IsSuccess.Should().BeTrue();
            ret.Status.Should().Be(Return.Closed);
        }
    }

    [Fact]
    public void Return_Close_FromReceived_Fails()
    {
        var ret = ValidReturn();

        ret.Close().IsFailure.Should().BeTrue();
        ret.Status.Should().Be(Return.Received);
    }

    [Fact]
    public void Return_Close_FromUnderInspection_Fails()
    {
        var ret = UnderInspectionReturn();

        ret.Close().IsFailure.Should().BeTrue();
        ret.Status.Should().Be(Return.UnderInspection);
    }

    [Fact]
    public void Return_Close_Twice_Fails()
    {
        var ret = UnderInspectionReturn();
        ret.MarkRestocked();
        ret.Close();

        ret.Close().IsFailure.Should().BeTrue();
        ret.Status.Should().Be(Return.Closed);
    }

    private static Return ValidReturn() =>
        Return.Create("RET-1", Return.SourcePosSale, SourceId, StoreId, null,
            "DAMAGED", Today, "key-1").Value!;

    private static Return UnderInspectionReturn()
    {
        var ret = ValidReturn();
        ret.StartInspection();
        return ret;
    }

    // ------------------------------------------------------------------
    // ReturnLine.
    // ------------------------------------------------------------------

    [Fact]
    public void ReturnLine_Create_Valid_StartsUnaccounted()
    {
        var line = ReturnLine.Create(Guid.NewGuid(), Guid.NewGuid(), 2m, ReturnLine.Good).Value!;

        line.QtyReturned.Should().Be(2m);
        line.QtyRestocked.Should().Be(0m);
        line.QtyDisposed.Should().Be(0m);
        line.Condition.Should().Be(ReturnLine.Good);
    }

    [Fact]
    public void ReturnLine_Create_EmptyReturnId_Fails()
    {
        ReturnLine.Create(Guid.Empty, Guid.NewGuid(), 1m, ReturnLine.Good)
            .IsFailure.Should().BeTrue();
    }

    [Fact]
    public void ReturnLine_Create_EmptySkuId_Fails()
    {
        ReturnLine.Create(Guid.NewGuid(), Guid.Empty, 1m, ReturnLine.Good)
            .IsFailure.Should().BeTrue();
    }

    [Fact]
    public void ReturnLine_Create_ZeroQty_Fails()
    {
        ReturnLine.Create(Guid.NewGuid(), Guid.NewGuid(), 0m, ReturnLine.Good)
            .IsFailure.Should().BeTrue();
    }

    [Fact]
    public void ReturnLine_Create_NegativeQty_Fails()
    {
        ReturnLine.Create(Guid.NewGuid(), Guid.NewGuid(), -1m, ReturnLine.Good)
            .IsFailure.Should().BeTrue();
    }

    [Fact]
    public void ReturnLine_Create_BadCondition_Fails()
    {
        ReturnLine.Create(Guid.NewGuid(), Guid.NewGuid(), 1m, "USED")
            .IsFailure.Should().BeTrue();
    }

    [Fact]
    public void ReturnLine_Create_StoresReturnedValueSnapshot()
    {
        var line = ReturnLine.Create(Guid.NewGuid(), Guid.NewGuid(), 2m, ReturnLine.Good,
            returnedValue: 660m).Value!;

        line.ReturnedValue.Should().Be(660m);
    }

    [Fact]
    public void ReturnLine_Create_NegativeReturnedValue_Fails()
    {
        ReturnLine.Create(Guid.NewGuid(), Guid.NewGuid(), 1m, ReturnLine.Good,
                returnedValue: -1m)
            .IsFailure.Should().BeTrue();
    }

    [Fact]
    public void ReturnLine_Create_DamagedAndExpired_Valid()
    {
        ReturnLine.Create(Guid.NewGuid(), Guid.NewGuid(), 1m, ReturnLine.Damaged)
            .IsSuccess.Should().BeTrue();
        ReturnLine.Create(Guid.NewGuid(), Guid.NewGuid(), 1m, ReturnLine.Expired)
            .IsSuccess.Should().BeTrue();
    }

    [Fact]
    public void ReturnLine_UpdateInspection_FullyAccounted_Succeeds()
    {
        var line = ReturnLine.Create(Guid.NewGuid(), Guid.NewGuid(), 2m, ReturnLine.Good).Value!;

        line.UpdateInspection(ReturnLine.Damaged, 1m, 1m).IsSuccess.Should().BeTrue();

        line.Condition.Should().Be(ReturnLine.Damaged);
        line.QtyRestocked.Should().Be(1m);
        line.QtyDisposed.Should().Be(1m);
    }

    [Fact]
    public void ReturnLine_UpdateInspection_Partial_Succeeds_RemainderInQuarantine()
    {
        var line = ReturnLine.Create(Guid.NewGuid(), Guid.NewGuid(), 2m, ReturnLine.Good).Value!;

        line.UpdateInspection(ReturnLine.Good, 1m, 0m).IsSuccess.Should().BeTrue();

        line.QtyRestocked.Should().Be(1m);
        line.QtyDisposed.Should().Be(0m);
    }

    [Fact]
    public void ReturnLine_UpdateInspection_OverAccounted_Fails()
    {
        var line = ReturnLine.Create(Guid.NewGuid(), Guid.NewGuid(), 2m, ReturnLine.Good).Value!;

        line.UpdateInspection(ReturnLine.Good, 2m, 1m).IsFailure.Should().BeTrue();
        line.QtyRestocked.Should().Be(0m);
        line.QtyDisposed.Should().Be(0m);
    }

    [Fact]
    public void ReturnLine_UpdateInspection_NegativeRestocked_Fails()
    {
        var line = ReturnLine.Create(Guid.NewGuid(), Guid.NewGuid(), 2m, ReturnLine.Good).Value!;

        line.UpdateInspection(ReturnLine.Good, -1m, 0m).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void ReturnLine_UpdateInspection_NegativeDisposed_Fails()
    {
        var line = ReturnLine.Create(Guid.NewGuid(), Guid.NewGuid(), 2m, ReturnLine.Good).Value!;

        line.UpdateInspection(ReturnLine.Good, 0m, -1m).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void ReturnLine_UpdateInspection_BadCondition_Fails()
    {
        var line = ReturnLine.Create(Guid.NewGuid(), Guid.NewGuid(), 2m, ReturnLine.Good).Value!;

        line.UpdateInspection("USED", 1m, 0m).IsFailure.Should().BeTrue();
    }

    // ------------------------------------------------------------------
    // Inspection.
    // ------------------------------------------------------------------

    [Fact]
    public void Inspection_Create_Valid()
    {
        var inspection = Inspection.Create(Guid.NewGuid(), Guid.NewGuid(),
            Inspection.Restock, "Saleable").Value!;

        inspection.Result.Should().Be(Inspection.Restock);
        inspection.Remarks.Should().Be("Saleable");
    }

    [Fact]
    public void Inspection_Create_NullRemarks_Valid()
    {
        Inspection.Create(Guid.NewGuid(), Guid.NewGuid(), Inspection.Dispose, null)
            .IsSuccess.Should().BeTrue();
    }

    [Fact]
    public void Inspection_Create_EmptyReturnId_Fails()
    {
        Inspection.Create(Guid.Empty, Guid.NewGuid(), Inspection.Restock, null)
            .IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Inspection_Create_EmptyInspector_Fails()
    {
        Inspection.Create(Guid.NewGuid(), Guid.Empty, Inspection.Restock, null)
            .IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Inspection_Create_BadResult_Fails()
    {
        Inspection.Create(Guid.NewGuid(), Guid.NewGuid(), "REPAIR", null)
            .IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Inspection_Create_AllThreeResults_Valid()
    {
        Inspection.Create(Guid.NewGuid(), Guid.NewGuid(), Inspection.Restock, null)
            .IsSuccess.Should().BeTrue();
        Inspection.Create(Guid.NewGuid(), Guid.NewGuid(), Inspection.Refurbish, null)
            .IsSuccess.Should().BeTrue();
        Inspection.Create(Guid.NewGuid(), Guid.NewGuid(), Inspection.Dispose, null)
            .IsSuccess.Should().BeTrue();
    }

    // ------------------------------------------------------------------
    // Refund.
    // ------------------------------------------------------------------

    [Fact]
    public void Refund_Create_Valid_StartsPending()
    {
        var refund = Refund.Create(Guid.NewGuid(), 330m, Refund.Upi).Value!;

        refund.Status.Should().Be(Refund.Pending);
        refund.Amount.Should().Be(330m);
        refund.Method.Should().Be(Refund.Upi);
        refund.ProcessedAt.Should().BeNull();
    }

    [Fact]
    public void Refund_Create_EmptyReturnId_Fails()
    {
        Refund.Create(Guid.Empty, 100m, Refund.Cash).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Refund_Create_ZeroAmount_Fails()
    {
        Refund.Create(Guid.NewGuid(), 0m, Refund.Cash).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Refund_Create_NegativeAmount_Fails()
    {
        Refund.Create(Guid.NewGuid(), -1m, Refund.Cash).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Refund_Create_BadMethod_Fails()
    {
        Refund.Create(Guid.NewGuid(), 100m, "CHEQUE").IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Refund_Create_AllFourMethods_Valid()
    {
        Refund.Create(Guid.NewGuid(), 100m, Refund.Cash).IsSuccess.Should().BeTrue();
        Refund.Create(Guid.NewGuid(), 100m, Refund.Upi).IsSuccess.Should().BeTrue();
        Refund.Create(Guid.NewGuid(), 100m, Refund.Card).IsSuccess.Should().BeTrue();
        Refund.Create(Guid.NewGuid(), 100m, Refund.Bank).IsSuccess.Should().BeTrue();
    }

    [Fact]
    public void Refund_Approve_FromPending_Succeeds()
    {
        var refund = Refund.Create(Guid.NewGuid(), 100m, Refund.Cash).Value!;

        refund.Approve().IsSuccess.Should().BeTrue();

        refund.Status.Should().Be(Refund.Approved);
    }

    [Fact]
    public void Refund_Approve_Twice_Fails()
    {
        var refund = Refund.Create(Guid.NewGuid(), 100m, Refund.Cash).Value!;
        refund.Approve();

        refund.Approve().IsFailure.Should().BeTrue();
        refund.Status.Should().Be(Refund.Approved);
    }

    [Fact]
    public void Refund_Process_FromApproved_Succeeds_StampsProcessedAt()
    {
        var refund = Refund.Create(Guid.NewGuid(), 100m, Refund.Cash).Value!;
        refund.Approve();
        var processedAt = DateTimeOffset.UtcNow;

        refund.Process(processedAt).IsSuccess.Should().BeTrue();

        refund.Status.Should().Be(Refund.Processed);
        refund.ProcessedAt.Should().Be(processedAt);
    }

    [Fact]
    public void Refund_Process_FromPending_Fails()
    {
        var refund = Refund.Create(Guid.NewGuid(), 100m, Refund.Cash).Value!;

        refund.Process(DateTimeOffset.UtcNow).IsFailure.Should().BeTrue();
        refund.Status.Should().Be(Refund.Pending);
        refund.ProcessedAt.Should().BeNull();
    }

    [Fact]
    public void Refund_Process_Twice_Fails()
    {
        var refund = Refund.Create(Guid.NewGuid(), 100m, Refund.Cash).Value!;
        refund.Approve();
        refund.Process(DateTimeOffset.UtcNow);

        refund.Process(DateTimeOffset.UtcNow).IsFailure.Should().BeTrue();
        refund.Status.Should().Be(Refund.Processed);
    }

    [Fact]
    public void Refund_Fail_FromPending_Succeeds()
    {
        var refund = Refund.Create(Guid.NewGuid(), 100m, Refund.Cash).Value!;

        refund.Fail().IsSuccess.Should().BeTrue();

        refund.Status.Should().Be(Refund.Failed);
    }

    [Fact]
    public void Refund_Fail_FromApproved_Succeeds()
    {
        var refund = Refund.Create(Guid.NewGuid(), 100m, Refund.Cash).Value!;
        refund.Approve();

        refund.Fail().IsSuccess.Should().BeTrue();

        refund.Status.Should().Be(Refund.Failed);
    }

    [Fact]
    public void Refund_Fail_FromProcessed_Fails()
    {
        var refund = Refund.Create(Guid.NewGuid(), 100m, Refund.Cash).Value!;
        refund.Approve();
        refund.Process(DateTimeOffset.UtcNow);

        refund.Fail().IsFailure.Should().BeTrue();
        refund.Status.Should().Be(Refund.Processed);
    }

    [Fact]
    public void Refund_Approve_AfterFail_Fails()
    {
        var refund = Refund.Create(Guid.NewGuid(), 100m, Refund.Cash).Value!;
        refund.Fail();

        refund.Approve().IsFailure.Should().BeTrue();
        refund.Status.Should().Be(Refund.Failed);
    }

    // ------------------------------------------------------------------
    // Exchange.
    // ------------------------------------------------------------------

    [Fact]
    public void Exchange_Create_Valid()
    {
        var exchange = Exchange.Create(Guid.NewGuid(), Guid.NewGuid(), 1m, 50m).Value!;

        exchange.Qty.Should().Be(1m);
        exchange.PriceDifference.Should().Be(50m);
    }

    [Fact]
    public void Exchange_Create_NegativePriceDifference_Valid_CustomerIsOwed()
    {
        var exchange = Exchange.Create(Guid.NewGuid(), Guid.NewGuid(), 1m, -25m).Value!;

        exchange.PriceDifference.Should().Be(-25m);
    }

    [Fact]
    public void Exchange_Create_ZeroPriceDifference_Valid()
    {
        Exchange.Create(Guid.NewGuid(), Guid.NewGuid(), 1m, 0m).IsSuccess.Should().BeTrue();
    }

    [Fact]
    public void Exchange_Create_EmptyReturnId_Fails()
    {
        Exchange.Create(Guid.Empty, Guid.NewGuid(), 1m, 0m).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Exchange_Create_EmptyNewSkuId_Fails()
    {
        Exchange.Create(Guid.NewGuid(), Guid.Empty, 1m, 0m).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Exchange_Create_ZeroQty_Fails()
    {
        Exchange.Create(Guid.NewGuid(), Guid.NewGuid(), 0m, 0m).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Exchange_Create_NegativeQty_Fails()
    {
        Exchange.Create(Guid.NewGuid(), Guid.NewGuid(), -1m, 0m).IsFailure.Should().BeTrue();
    }
}
