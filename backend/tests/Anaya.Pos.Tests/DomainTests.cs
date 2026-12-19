using Anaya.Pos.Domain;
using FluentAssertions;
using Xunit;

namespace Anaya.Pos.Tests;

/// <summary>
/// Domain tests for the POS service: every factory's validation cases, the
/// Id fix (every factory assigns a non-empty Guid; two creates give distinct
/// ids — the Catalog v1 Guid.Empty outbox bug must not recur), and the
/// lifecycle transitions (day session OPEN → CLOSED with variance, sale
/// DRAFT → COMPLETED → VOIDED, payment AUTHORISED → CAPTURED/FAILED →
/// REFUNDED, offline queue QUEUED → SYNCED/FAILED/CONFLICT → retry,
/// conflict OPEN → RESOLVED). No database needed. POS owns the till day and
/// the invoice — it never touches stock quantities directly; the stock
/// movement is Inventory's job, driven by the PosSaleCompleted/Voided
/// events.
/// </summary>
public sealed class DomainTests
{
    private static readonly Guid StoreId = Guid.NewGuid();
    private static readonly Guid TillId = Guid.NewGuid();
    private static readonly Guid OpenedBy = Guid.NewGuid();

    // ------------------------------------------------------------------
    // Id fix: every factory assigns a non-empty Guid, distinct per create.
    // ------------------------------------------------------------------

    [Fact]
    public void EveryFactory_AssignsNonEmptyDistinctIds()
    {
        var session1 = DaySession.Create(StoreId, TillId, OpenedBy, 5000m).Value!;
        var session2 = DaySession.Create(StoreId, TillId, OpenedBy, 5000m).Value!;
        session1.Id.Should().NotBe(Guid.Empty);
        session1.Id.Should().NotBe(session2.Id);

        var sale1 = Sale.Create("INV-1", StoreId, TillId, session1.Id, null, false, "key-1").Value!;
        var sale2 = Sale.Create("INV-2", StoreId, TillId, session1.Id, null, false, "key-2").Value!;
        sale1.Id.Should().NotBe(Guid.Empty);
        sale1.Id.Should().NotBe(sale2.Id);

        var line1 = SaleLine.Create(sale1.Id, Guid.NewGuid(), 1m, 100m, 0m, 18m, null).Value!;
        var line2 = SaleLine.Create(sale1.Id, Guid.NewGuid(), 1m, 100m, 0m, 18m, null).Value!;
        line1.Id.Should().NotBe(Guid.Empty);
        line1.Id.Should().NotBe(line2.Id);

        var payment1 = SalePayment.Create(sale1.Id, "CASH", 100m, null, null).Value!;
        var payment2 = SalePayment.Create(sale1.Id, "CASH", 100m, null, null).Value!;
        payment1.Id.Should().NotBe(Guid.Empty);
        payment1.Id.Should().NotBe(payment2.Id);

        var void1 = Domain.Void.Create(sale1.Id, "CUSTOMER_LEFT", Guid.NewGuid(), Guid.NewGuid()).Value!;
        var void2 = Domain.Void.Create(sale1.Id, "CUSTOMER_LEFT", Guid.NewGuid(), Guid.NewGuid()).Value!;
        void1.Id.Should().NotBe(Guid.Empty);
        void1.Id.Should().NotBe(void2.Id);

        var queue1 = OfflineSyncQueue.Create("SALE", Guid.NewGuid(), "{}").Value!;
        var queue2 = OfflineSyncQueue.Create("SALE", Guid.NewGuid(), "{}").Value!;
        queue1.Id.Should().NotBe(Guid.Empty);
        queue1.Id.Should().NotBe(queue2.Id);

        var conflict1 = SyncConflict.Create("SALE", Guid.NewGuid(), null, null).Value!;
        var conflict2 = SyncConflict.Create("SALE", Guid.NewGuid(), null, null).Value!;
        conflict1.Id.Should().NotBe(Guid.Empty);
        conflict1.Id.Should().NotBe(conflict2.Id);
    }

    // ------------------------------------------------------------------
    // DaySession.
    // ------------------------------------------------------------------

    [Fact]
    public void DaySession_Create_Valid_StartsOpen()
    {
        var session = DaySession.Create(StoreId, TillId, OpenedBy, 5000m).Value!;

        session.Status.Should().Be(DaySession.Open);
        session.StoreId.Should().Be(StoreId);
        session.TillId.Should().Be(TillId);
        session.OpenedBy.Should().Be(OpenedBy);
        session.OpeningCash.Should().Be(5000m);
        session.ClosedAt.Should().BeNull();
        session.ClosingCash.Should().BeNull();
        session.ExpectedCash.Should().BeNull();
        session.Variance.Should().BeNull();
        session.OpenedAt.Should().BeCloseTo(DateTimeOffset.UtcNow, TimeSpan.FromMinutes(1));
    }

    [Fact]
    public void DaySession_Create_ZeroOpeningCash_Allowed()
    {
        DaySession.Create(StoreId, TillId, OpenedBy, 0m).IsSuccess.Should().BeTrue();
    }

    [Fact]
    public void DaySession_Create_EmptyStoreId_Fails()
    {
        DaySession.Create(Guid.Empty, TillId, OpenedBy, 5000m).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void DaySession_Create_EmptyTillId_Fails()
    {
        DaySession.Create(StoreId, Guid.Empty, OpenedBy, 5000m).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void DaySession_Create_EmptyOpenedBy_Fails()
    {
        DaySession.Create(StoreId, TillId, Guid.Empty, 5000m).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void DaySession_Create_NegativeOpeningCash_Fails()
    {
        DaySession.Create(StoreId, TillId, OpenedBy, -1m).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void DaySession_Close_Valid_SetsClosedAndVariance()
    {
        var session = DaySession.Create(StoreId, TillId, OpenedBy, 5000m).Value!;

        var result = session.Close(5330m, 5330m);

        result.IsSuccess.Should().BeTrue();
        session.Status.Should().Be(DaySession.Closed);
        session.ClosingCash.Should().Be(5330m);
        session.ExpectedCash.Should().Be(5330m);
        session.Variance.Should().Be(0m);
        session.ClosedAt.Should().NotBeNull();
    }

    [Fact]
    public void DaySession_Close_ShortTill_NegativeVariance()
    {
        var session = DaySession.Create(StoreId, TillId, OpenedBy, 5000m).Value!;

        session.Close(5280m, 5330m).IsSuccess.Should().BeTrue();

        session.Variance.Should().Be(-50m);
    }

    [Fact]
    public void DaySession_Close_AlreadyClosed_Fails()
    {
        var session = DaySession.Create(StoreId, TillId, OpenedBy, 5000m).Value!;
        session.Close(5000m, 5000m);

        session.Close(5000m, 5000m).IsFailure.Should().BeTrue();
        session.Status.Should().Be(DaySession.Closed);
    }

    [Fact]
    public void DaySession_Close_NegativeClosingCash_Fails()
    {
        var session = DaySession.Create(StoreId, TillId, OpenedBy, 5000m).Value!;

        session.Close(-1m, 5000m).IsFailure.Should().BeTrue();
        session.Status.Should().Be(DaySession.Open);
    }

    [Fact]
    public void DaySession_Close_NegativeExpectedCash_AllowedForPayouts()
    {
        // Slice 6: recorded payouts can exceed takings; blind close must
        // show the negative expected figure, not refuse to close.
        var session = DaySession.Create(StoreId, TillId, OpenedBy, 5000m).Value!;

        session.Close(0m, -100m).IsSuccess.Should().BeTrue();
        session.Variance.Should().Be(100m);
    }

    // ------------------------------------------------------------------
    // Sale.
    // ------------------------------------------------------------------

    [Fact]
    public void Sale_Create_Valid_StartsDraftWithZeroTotals()
    {
        var sessionId = Guid.NewGuid();
        var sale = Sale.Create("INV-1001", StoreId, TillId, sessionId, null, false, "key-1").Value!;

        sale.Status.Should().Be(Sale.Draft);
        sale.InvoiceNumber.Should().Be("INV-1001");
        sale.DaySessionId.Should().Be(sessionId);
        sale.CustomerId.Should().BeNull();
        sale.Subtotal.Should().Be(0m);
        sale.DiscountTotal.Should().Be(0m);
        sale.TaxTotal.Should().Be(0m);
        sale.GrandTotal.Should().Be(0m);
        sale.OfflineCreated.Should().BeFalse();
        sale.SyncedAt.Should().BeNull();
    }

    [Fact]
    public void Sale_Create_TrimsInvoiceNumberAndKey()
    {
        var sale = Sale.Create("  INV-1001  ", StoreId, TillId, Guid.NewGuid(), null, false, "  key-1  ").Value!;

        sale.InvoiceNumber.Should().Be("INV-1001");
        sale.IdempotencyKey.Should().Be("key-1");
    }

    [Fact]
    public void Sale_Create_EmptyInvoiceNumber_Fails()
    {
        Sale.Create("", StoreId, TillId, Guid.NewGuid(), null, false, "key-1").IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Sale_Create_EmptyStoreId_Fails()
    {
        Sale.Create("INV-1", Guid.Empty, TillId, Guid.NewGuid(), null, false, "key-1").IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Sale_Create_EmptyTillId_Fails()
    {
        Sale.Create("INV-1", StoreId, Guid.Empty, Guid.NewGuid(), null, false, "key-1").IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Sale_Create_EmptyDaySessionId_Fails()
    {
        Sale.Create("INV-1", StoreId, TillId, Guid.Empty, null, false, "key-1").IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Sale_Create_EmptyCustomerId_Fails()
    {
        Sale.Create("INV-1", StoreId, TillId, Guid.NewGuid(), Guid.Empty, false, "key-1").IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Sale_Create_EmptyIdempotencyKey_Fails()
    {
        Sale.Create("INV-1", StoreId, TillId, Guid.NewGuid(), null, false, "").IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Sale_Recalculate_DerivesTotalsFromLines()
    {
        var sale = Sale.Create("INV-1", StoreId, TillId, Guid.NewGuid(), null, false, "key-1").Value!;
        var lines = new[]
        {
            // 2 x 100 - 10 discount, 18% tax on 190 = 34.20, total 224.20
            SaleLine.Create(sale.Id, Guid.NewGuid(), 2m, 100m, 10m, 18m, null).Value!,
            // 1 x 66, no discount, 0% tax, total 66.00
            SaleLine.Create(sale.Id, Guid.NewGuid(), 1m, 66m, 0m, 0m, null).Value!,
        };

        sale.Recalculate(lines).IsSuccess.Should().BeTrue();

        sale.Subtotal.Should().Be(266m);
        sale.DiscountTotal.Should().Be(10m);
        sale.TaxTotal.Should().Be(34.20m);
        sale.GrandTotal.Should().Be(290.20m);
    }

    [Fact]
    public void Sale_Recalculate_EmptyLines_ZeroesTotals()
    {
        var sale = Sale.Create("INV-1", StoreId, TillId, Guid.NewGuid(), null, false, "key-1").Value!;

        sale.Recalculate(Array.Empty<SaleLine>()).IsSuccess.Should().BeTrue();

        sale.GrandTotal.Should().Be(0m);
    }

    [Fact]
    public void Sale_Recalculate_CompletedSale_Fails()
    {
        var sale = Sale.Create("INV-1", StoreId, TillId, Guid.NewGuid(), null, false, "key-1").Value!;
        sale.Complete();

        sale.Recalculate(Array.Empty<SaleLine>()).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Sale_Complete_Draft_Succeeds_AndSecondComplete_Fails()
    {
        var sale = Sale.Create("INV-1", StoreId, TillId, Guid.NewGuid(), null, false, "key-1").Value!;

        sale.Complete().IsSuccess.Should().BeTrue();
        sale.Status.Should().Be(Sale.Completed);

        sale.Complete().IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Sale_Void_Completed_Succeeds_AndSecondVoid_Fails()
    {
        var sale = Sale.Create("INV-1", StoreId, TillId, Guid.NewGuid(), null, false, "key-1").Value!;
        sale.Complete();

        sale.Void().IsSuccess.Should().BeTrue();
        sale.Status.Should().Be(Sale.Voided);

        sale.Void().IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Sale_Void_Draft_Fails()
    {
        var sale = Sale.Create("INV-1", StoreId, TillId, Guid.NewGuid(), null, false, "key-1").Value!;

        sale.Void().IsFailure.Should().BeTrue();
        sale.Status.Should().Be(Sale.Draft);
    }

    [Fact]
    public void Sale_MarkReturned_Completed_Succeeds_AndStaysReturned()
    {
        var sale = Sale.Create("INV-1", StoreId, TillId, Guid.NewGuid(), null, false, "key-1").Value!;
        sale.Complete();

        sale.MarkReturned().IsSuccess.Should().BeTrue();
        sale.Status.Should().Be(Sale.Returned);

        // A second partial return against the same bill stays RETURNED.
        sale.MarkReturned().IsSuccess.Should().BeTrue();
        sale.Status.Should().Be(Sale.Returned);
    }

    [Fact]
    public void Sale_MarkReturned_DraftAndVoided_Fail()
    {
        var draft = Sale.Create("INV-1", StoreId, TillId, Guid.NewGuid(), null, false, "key-1").Value!;
        draft.MarkReturned().IsFailure.Should().BeTrue();
        draft.Status.Should().Be(Sale.Draft);

        var voided = Sale.Create("INV-2", StoreId, TillId, Guid.NewGuid(), null, false, "key-2").Value!;
        voided.Complete();
        voided.Void();
        voided.MarkReturned().IsFailure.Should().BeTrue();
        voided.Status.Should().Be(Sale.Voided);
    }

    [Fact]
    public void SaleLine_RecordReturn_AccumulatesUpToSoldQty_ThenFails()
    {
        var line = SaleLine.Create(Guid.NewGuid(), Guid.NewGuid(), 10m, 100m, 0m, 0m, null).Value!;

        line.RecordReturn(4m).IsSuccess.Should().BeTrue();
        line.QtyReturned.Should().Be(4m);
        line.RemainingToReturn.Should().Be(6m);

        line.RecordReturn(7m).IsFailure.Should().BeTrue();
        line.QtyReturned.Should().Be(4m);

        line.RecordReturn(6m).IsSuccess.Should().BeTrue();
        line.RemainingToReturn.Should().Be(0m);
        line.RecordReturn(1m).IsFailure.Should().BeTrue();
        line.RecordReturn(0m).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Sale_MarkSynced_Offline_Succeeds_AndSecondMark_Fails()
    {
        var sale = Sale.Create("INV-1", StoreId, TillId, Guid.NewGuid(), null, true, "key-1").Value!;

        sale.MarkSynced().IsSuccess.Should().BeTrue();
        sale.SyncedAt.Should().NotBeNull();

        sale.MarkSynced().IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Sale_MarkSynced_OnlineSale_Fails()
    {
        var sale = Sale.Create("INV-1", StoreId, TillId, Guid.NewGuid(), null, false, "key-1").Value!;

        sale.MarkSynced().IsFailure.Should().BeTrue();
        sale.SyncedAt.Should().BeNull();
    }

    // ------------------------------------------------------------------
    // SaleLine.
    // ------------------------------------------------------------------

    [Fact]
    public void SaleLine_Create_Valid_ComputesTaxAndTotal()
    {
        // 2 x 100 - 10 discount = 190; 18% tax = 34.20; total 224.20.
        var line = SaleLine.Create(Guid.NewGuid(), Guid.NewGuid(), 2m, 100m, 10m, 18m, null).Value!;

        line.TaxAmount.Should().Be(34.20m);
        line.LineTotal.Should().Be(224.20m);
    }

    [Fact]
    public void SaleLine_Create_RoundsTaxHalfAwayFromZero()
    {
        // 3 x 33.33 = 99.99; 10% tax = 9.999 -> 10.00 (away from zero).
        var line = SaleLine.Create(Guid.NewGuid(), Guid.NewGuid(), 3m, 33.33m, 0m, 10m, null).Value!;

        line.TaxAmount.Should().Be(10.00m);
        line.LineTotal.Should().Be(109.99m);
    }

    [Fact]
    public void SaleLine_Create_ZeroTaxRate_ZeroTax()
    {
        var line = SaleLine.Create(Guid.NewGuid(), Guid.NewGuid(), 1m, 66m, 0m, 0m, null).Value!;

        line.TaxAmount.Should().Be(0m);
        line.LineTotal.Should().Be(66m);
    }

    [Fact]
    public void SaleLine_Create_EmptySaleId_Fails()
    {
        SaleLine.Create(Guid.Empty, Guid.NewGuid(), 1m, 100m, 0m, 18m, null).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void SaleLine_Create_EmptySkuId_Fails()
    {
        SaleLine.Create(Guid.NewGuid(), Guid.Empty, 1m, 100m, 0m, 18m, null).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void SaleLine_Create_ZeroQty_Fails()
    {
        SaleLine.Create(Guid.NewGuid(), Guid.NewGuid(), 0m, 100m, 0m, 18m, null).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void SaleLine_Create_NegativeUnitPrice_Fails()
    {
        SaleLine.Create(Guid.NewGuid(), Guid.NewGuid(), 1m, -1m, 0m, 18m, null).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void SaleLine_Create_NegativeDiscount_Fails()
    {
        SaleLine.Create(Guid.NewGuid(), Guid.NewGuid(), 1m, 100m, -1m, 18m, null).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void SaleLine_Create_DiscountAboveLineValue_Fails()
    {
        SaleLine.Create(Guid.NewGuid(), Guid.NewGuid(), 1m, 100m, 101m, 18m, null).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void SaleLine_Create_DiscountEqualToLineValue_Allowed()
    {
        // A free line: discount == value, tax 0, total 0.
        var line = SaleLine.Create(Guid.NewGuid(), Guid.NewGuid(), 1m, 100m, 100m, 18m, null).Value!;

        line.TaxAmount.Should().Be(0m);
        line.LineTotal.Should().Be(0m);
    }

    [Fact]
    public void SaleLine_Create_NegativeTaxRate_Fails()
    {
        SaleLine.Create(Guid.NewGuid(), Guid.NewGuid(), 1m, 100m, 0m, -1m, null).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void SaleLine_Create_EmptyBatchId_Fails()
    {
        SaleLine.Create(Guid.NewGuid(), Guid.NewGuid(), 1m, 100m, 0m, 18m, Guid.Empty).IsFailure.Should().BeTrue();
    }

    // ------------------------------------------------------------------
    // SalePayment.
    // ------------------------------------------------------------------

    [Fact]
    public void SalePayment_Create_Valid_DefaultsAuthorised()
    {
        var payment = SalePayment.Create(Guid.NewGuid(), "CASH", 330m, null, null).Value!;

        payment.Status.Should().Be(SalePayment.Authorised);
        payment.Method.Should().Be("CASH");
        payment.Amount.Should().Be(330m);
        payment.Reference.Should().BeNull();
    }

    [Fact]
    public void SalePayment_Create_NormalisesMethodAndStatus()
    {
        var payment = SalePayment.Create(Guid.NewGuid(), "upi", 100m, "  UPI-REF  ", "captured").Value!;

        payment.Method.Should().Be("UPI");
        payment.Status.Should().Be("CAPTURED");
        payment.Reference.Should().Be("UPI-REF");
    }

    [Fact]
    public void SalePayment_Create_EmptySaleId_Fails()
    {
        SalePayment.Create(Guid.Empty, "CASH", 100m, null, null).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void SalePayment_Create_UnknownMethod_Fails()
    {
        SalePayment.Create(Guid.NewGuid(), "BARTER", 100m, null, null).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void SalePayment_Create_ZeroAmount_Fails()
    {
        SalePayment.Create(Guid.NewGuid(), "CASH", 0m, null, null).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void SalePayment_Create_UnknownStatus_Fails()
    {
        SalePayment.Create(Guid.NewGuid(), "CASH", 100m, null, "PENDING").IsFailure.Should().BeTrue();
    }

    [Fact]
    public void SalePayment_CountsTowardTotal_OnlyAuthorisedAndCaptured()
    {
        SalePayment.CountsTowardTotal(SalePayment.Authorised).Should().BeTrue();
        SalePayment.CountsTowardTotal(SalePayment.Captured).Should().BeTrue();
        SalePayment.CountsTowardTotal(SalePayment.Failed).Should().BeFalse();
        SalePayment.CountsTowardTotal(SalePayment.Refunded).Should().BeFalse();
    }

    [Fact]
    public void SalePayment_ChangeStatus_AuthorisedToCaptured_AndToFailed()
    {
        var toCaptured = SalePayment.Create(Guid.NewGuid(), "CARD", 100m, null, null).Value!;
        toCaptured.ChangeStatus("CAPTURED").IsSuccess.Should().BeTrue();
        toCaptured.Status.Should().Be("CAPTURED");

        var toFailed = SalePayment.Create(Guid.NewGuid(), "CARD", 100m, null, null).Value!;
        toFailed.ChangeStatus("FAILED").IsSuccess.Should().BeTrue();
        toFailed.Status.Should().Be("FAILED");
    }

    [Fact]
    public void SalePayment_ChangeStatus_CapturedToRefunded()
    {
        var payment = SalePayment.Create(Guid.NewGuid(), "CARD", 100m, null, "CAPTURED").Value!;

        payment.ChangeStatus("REFUNDED").IsSuccess.Should().BeTrue();
        payment.Status.Should().Be("REFUNDED");
    }

    [Fact]
    public void SalePayment_ChangeStatus_AuthorisedToRefunded_Fails()
    {
        var payment = SalePayment.Create(Guid.NewGuid(), "CARD", 100m, null, null).Value!;

        payment.ChangeStatus("REFUNDED").IsFailure.Should().BeTrue();
        payment.Status.Should().Be("AUTHORISED");
    }

    [Fact]
    public void SalePayment_ChangeStatus_TerminalStates_CannotMove()
    {
        var failed = SalePayment.Create(Guid.NewGuid(), "CARD", 100m, null, "FAILED").Value!;
        failed.ChangeStatus("CAPTURED").IsFailure.Should().BeTrue();

        var refunded = SalePayment.Create(Guid.NewGuid(), "CARD", 100m, null, "REFUNDED").Value!;
        refunded.ChangeStatus("AUTHORISED").IsFailure.Should().BeTrue();
    }

    [Fact]
    public void SalePayment_ChangeStatus_UnknownStatus_Fails()
    {
        var payment = SalePayment.Create(Guid.NewGuid(), "CARD", 100m, null, null).Value!;

        payment.ChangeStatus("PENDING").IsFailure.Should().BeTrue();
    }

    // ------------------------------------------------------------------
    // Void.
    // ------------------------------------------------------------------

    [Fact]
    public void Void_Create_Valid()
    {
        var saleId = Guid.NewGuid();
        var voidedBy = Guid.NewGuid();
        var approvedBy = Guid.NewGuid();

        var record = Domain.Void.Create(saleId, "CUSTOMER_LEFT", voidedBy, approvedBy).Value!;

        record.SaleId.Should().Be(saleId);
        record.ReasonCode.Should().Be("CUSTOMER_LEFT");
        record.VoidedBy.Should().Be(voidedBy);
        record.ApprovedBy.Should().Be(approvedBy);
        record.VoidedAt.Should().BeCloseTo(DateTimeOffset.UtcNow, TimeSpan.FromMinutes(1));
    }

    [Fact]
    public void Void_Create_EmptySaleId_Fails()
    {
        Domain.Void.Create(Guid.Empty, "R", Guid.NewGuid(), Guid.NewGuid()).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Void_Create_EmptyReasonCode_Fails()
    {
        Domain.Void.Create(Guid.NewGuid(), "", Guid.NewGuid(), Guid.NewGuid()).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Void_Create_EmptyVoidedBy_Fails()
    {
        Domain.Void.Create(Guid.NewGuid(), "R", Guid.Empty, Guid.NewGuid()).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Void_Create_EmptyApprovedBy_Fails()
    {
        Domain.Void.Create(Guid.NewGuid(), "R", Guid.NewGuid(), Guid.Empty).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Void_Create_SelfApproval_Fails()
    {
        var person = Guid.NewGuid();

        Domain.Void.Create(Guid.NewGuid(), "R", person, person).IsFailure.Should().BeTrue();
    }

    // ------------------------------------------------------------------
    // OfflineSyncQueue.
    // ------------------------------------------------------------------

    [Fact]
    public void OfflineSyncQueue_Create_Valid_StartsQueued()
    {
        var entry = OfflineSyncQueue.Create("SALE", Guid.NewGuid(), "{\"total\":330}").Value!;

        entry.Status.Should().Be(OfflineSyncQueue.Queued);
        entry.Attempts.Should().Be(0);
        entry.LastError.Should().BeNull();
    }

    [Fact]
    public void OfflineSyncQueue_Create_EmptyDocumentType_Fails()
    {
        OfflineSyncQueue.Create("", Guid.NewGuid(), "{}").IsFailure.Should().BeTrue();
    }

    [Fact]
    public void OfflineSyncQueue_Create_EmptyDocumentId_Fails()
    {
        OfflineSyncQueue.Create("SALE", Guid.Empty, "{}").IsFailure.Should().BeTrue();
    }

    [Fact]
    public void OfflineSyncQueue_Create_EmptyPayload_Fails()
    {
        OfflineSyncQueue.Create("SALE", Guid.NewGuid(), "").IsFailure.Should().BeTrue();
    }

    [Fact]
    public void OfflineSyncQueue_MarkSynced_Queued_Succeeds_AndSecondMark_Fails()
    {
        var entry = OfflineSyncQueue.Create("SALE", Guid.NewGuid(), "{}").Value!;

        entry.MarkSynced().IsSuccess.Should().BeTrue();
        entry.Status.Should().Be(OfflineSyncQueue.Synced);

        entry.MarkSynced().IsFailure.Should().BeTrue();
    }

    [Fact]
    public void OfflineSyncQueue_MarkFailed_Queued_SetsFailedAndAttempts()
    {
        var entry = OfflineSyncQueue.Create("SALE", Guid.NewGuid(), "{}").Value!;

        entry.MarkFailed("  timeout  ").IsSuccess.Should().BeTrue();

        entry.Status.Should().Be(OfflineSyncQueue.Failed);
        entry.Attempts.Should().Be(1);
        entry.LastError.Should().Be("timeout");
    }

    [Fact]
    public void OfflineSyncQueue_MarkFailed_NonQueued_Fails()
    {
        var entry = OfflineSyncQueue.Create("SALE", Guid.NewGuid(), "{}").Value!;
        entry.MarkSynced();

        entry.MarkFailed("x").IsFailure.Should().BeTrue();
    }

    [Fact]
    public void OfflineSyncQueue_MarkConflict_Queued_Succeeds()
    {
        var entry = OfflineSyncQueue.Create("SALE", Guid.NewGuid(), "{}").Value!;

        entry.MarkConflict().IsSuccess.Should().BeTrue();
        entry.Status.Should().Be(OfflineSyncQueue.Conflict);
    }

    [Fact]
    public void OfflineSyncQueue_Retry_Failed_Succeeds_AndQueued_Fails()
    {
        var failed = OfflineSyncQueue.Create("SALE", Guid.NewGuid(), "{}").Value!;
        failed.MarkFailed("x");

        failed.Retry().IsSuccess.Should().BeTrue();
        failed.Status.Should().Be(OfflineSyncQueue.Queued);

        var queued = OfflineSyncQueue.Create("SALE", Guid.NewGuid(), "{}").Value!;
        queued.Retry().IsFailure.Should().BeTrue();
    }

    [Fact]
    public void OfflineSyncQueue_RetryAfterConflictResolved_Conflict_Succeeds()
    {
        var entry = OfflineSyncQueue.Create("SALE", Guid.NewGuid(), "{}").Value!;
        entry.MarkConflict();

        entry.RetryAfterConflictResolved().IsSuccess.Should().BeTrue();
        entry.Status.Should().Be(OfflineSyncQueue.Queued);
    }

    [Fact]
    public void OfflineSyncQueue_RetryAfterConflictResolved_NonConflict_Fails()
    {
        var entry = OfflineSyncQueue.Create("SALE", Guid.NewGuid(), "{}").Value!;

        entry.RetryAfterConflictResolved().IsFailure.Should().BeTrue();
    }

    // ------------------------------------------------------------------
    // SyncConflict.
    // ------------------------------------------------------------------

    [Fact]
    public void SyncConflict_Create_Valid_StartsOpen()
    {
        var entry = SyncConflict.Create("SALE", Guid.NewGuid(), "{\"total\":330}", "{\"total\":300}").Value!;

        entry.Status.Should().Be(SyncConflict.Open);
        entry.ResolvedBy.Should().BeNull();
        entry.Resolution.Should().BeNull();
    }

    [Fact]
    public void SyncConflict_Create_WhitespacePayloads_BecomeNull()
    {
        var entry = SyncConflict.Create("SALE", Guid.NewGuid(), "  ", null).Value!;

        entry.LocalPayload.Should().BeNull();
        entry.ServerPayload.Should().BeNull();
    }

    [Fact]
    public void SyncConflict_Create_EmptyDocumentType_Fails()
    {
        SyncConflict.Create("", Guid.NewGuid(), null, null).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void SyncConflict_Create_EmptyDocumentId_Fails()
    {
        SyncConflict.Create("SALE", Guid.Empty, null, null).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void SyncConflict_Resolve_Open_Succeeds_AndSecondResolve_Fails()
    {
        var entry = SyncConflict.Create("SALE", Guid.NewGuid(), null, null).Value!;
        var resolver = Guid.NewGuid();

        entry.Resolve(resolver, "  SERVER_WINS  ").IsSuccess.Should().BeTrue();

        entry.Status.Should().Be(SyncConflict.Resolved);
        entry.ResolvedBy.Should().Be(resolver);
        entry.Resolution.Should().Be("SERVER_WINS");

        entry.Resolve(resolver, "LOCAL_WINS").IsFailure.Should().BeTrue();
    }

    [Fact]
    public void SyncConflict_Resolve_EmptyResolvedBy_Fails()
    {
        var entry = SyncConflict.Create("SALE", Guid.NewGuid(), null, null).Value!;

        entry.Resolve(Guid.Empty, "SERVER_WINS").IsFailure.Should().BeTrue();
    }

    [Fact]
    public void SyncConflict_Resolve_EmptyResolution_Fails()
    {
        var entry = SyncConflict.Create("SALE", Guid.NewGuid(), null, null).Value!;

        entry.Resolve(Guid.NewGuid(), "").IsFailure.Should().BeTrue();
    }
}
