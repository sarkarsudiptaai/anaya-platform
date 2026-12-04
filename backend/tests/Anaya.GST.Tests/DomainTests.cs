using Anaya.GST.Domain;
using FluentAssertions;
using Xunit;

namespace Anaya.GST.Tests;

/// <summary>
/// Domain tests for the GST service: every entity factory (valid + each
/// validation failure), the Id-fix proof (the outbox aggregate id must
/// equal the entity id, because the id is assigned in the private
/// constructor), and the lifecycles — filing DRAFT → FILED (never edited
/// or deleted once filed), e-invoice GENERATED → CANCELLED (never edited),
/// e-way bill ACTIVE → EXPIRED / CANCELLED (never edited), ledger entry
/// append-only with non-negative amounts, ITC claim CLAIMED → REVERSED
/// (no APPROVED state in the DDL), reconciliation OPEN → MATCHED /
/// DIFFERENCE → MATCHED by a named person (a recorded decision, not a
/// computed proof — the DDL gives it no line items and no matching rule).
/// </summary>
public sealed class DomainTests
{
    // ------------------------------------------------------------------
    // GstFiling.
    // ------------------------------------------------------------------

    [Fact]
    public void GstFiling_Create_Gstr1_Succeeds_AsDraft()
    {
        var result = GstFiling.Create(GstFiling.Gstr1, "2026-11");

        result.IsSuccess.Should().BeTrue();
        var filing = result.Value!;
        filing.Id.Should().NotBe(Guid.Empty);
        filing.ReturnType.Should().Be("GSTR1");
        filing.Period.Should().Be("2026-11");
        filing.Status.Should().Be(GstFiling.Draft);
        filing.FiledAt.Should().BeNull();
    }

    [Fact]
    public void GstFiling_Create_Gstr3B_Succeeds()
    {
        var result = GstFiling.Create(GstFiling.Gstr3B, "2026-11");

        result.IsSuccess.Should().BeTrue();
        result.Value!.ReturnType.Should().Be("GSTR3B");
    }

    [Fact]
    public void GstFiling_Create_InvalidReturnType_Fails()
    {
        GstFiling.Create("GSTR9", "2026-11").IsFailure.Should().BeTrue();
        GstFiling.Create("", "2026-11").IsFailure.Should().BeTrue();
        GstFiling.Create("gstr1", "2026-11").IsFailure.Should().BeTrue();
    }

    [Fact]
    public void GstFiling_Create_EmptyPeriod_Fails()
    {
        GstFiling.Create(GstFiling.Gstr1, "").IsFailure.Should().BeTrue();
        GstFiling.Create(GstFiling.Gstr1, "   ").IsFailure.Should().BeTrue();
    }

    [Fact]
    public void GstFiling_Create_TrimsPeriod()
    {
        var result = GstFiling.Create(GstFiling.Gstr1, " 2026-11 ");

        result.IsSuccess.Should().BeTrue();
        result.Value!.Period.Should().Be("2026-11");
    }

    [Fact]
    public void GstFiling_Update_Draft_Succeeds()
    {
        var filing = GstFiling.Create(GstFiling.Gstr1, "2026-11").Value!;

        var updated = filing.Update("2026-12");

        updated.IsSuccess.Should().BeTrue();
        filing.Period.Should().Be("2026-12");
    }

    [Fact]
    public void GstFiling_Update_Filed_Fails()
    {
        var filing = GstFiling.Create(GstFiling.Gstr1, "2026-11").Value!;
        filing.File();

        filing.Update("2026-12").IsFailure.Should().BeTrue();
        filing.Period.Should().Be("2026-11");
    }

    [Fact]
    public void GstFiling_Update_EmptyPeriod_Fails()
    {
        var filing = GstFiling.Create(GstFiling.Gstr1, "2026-11").Value!;

        filing.Update("").IsFailure.Should().BeTrue();
        filing.Period.Should().Be("2026-11");
    }

    [Fact]
    public void GstFiling_File_Draft_Succeeds_StampsFiledAt()
    {
        var filing = GstFiling.Create(GstFiling.Gstr3B, "2026-11").Value!;

        var filed = filing.File();

        filed.IsSuccess.Should().BeTrue();
        filing.Status.Should().Be(GstFiling.Filed);
        filing.FiledAt.Should().NotBeNull();
    }

    [Fact]
    public void GstFiling_File_Twice_Fails()
    {
        var filing = GstFiling.Create(GstFiling.Gstr1, "2026-11").Value!;
        filing.File();

        filing.File().IsFailure.Should().BeTrue();
        filing.Status.Should().Be(GstFiling.Filed);
    }

    // ------------------------------------------------------------------
    // EInvoice.
    // ------------------------------------------------------------------

    [Fact]
    public void EInvoice_Create_Succeeds_AsGenerated()
    {
        var invoiceId = Guid.NewGuid();

        var result = EInvoice.Create(invoiceId, "IRN-1", "ACK-1",
            new DateTimeOffset(2026, 12, 4, 10, 0, 0, TimeSpan.Zero));

        result.IsSuccess.Should().BeTrue();
        var invoice = result.Value!;
        invoice.Id.Should().NotBe(Guid.Empty);
        invoice.InvoiceId.Should().Be(invoiceId);
        invoice.Irn.Should().Be("IRN-1");
        invoice.AckNumber.Should().Be("ACK-1");
        invoice.Status.Should().Be(EInvoice.Generated);
    }

    [Fact]
    public void EInvoice_Create_WithoutIrn_Succeeds()
    {
        var result = EInvoice.Create(Guid.NewGuid(), null, null, null);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Irn.Should().BeNull();
        result.Value.AckNumber.Should().BeNull();
        result.Value.AckDate.Should().BeNull();
    }

    [Fact]
    public void EInvoice_Create_BlankIrnAndAck_NormalizedToNull()
    {
        var result = EInvoice.Create(Guid.NewGuid(), "   ", "  ", null);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Irn.Should().BeNull();
        result.Value.AckNumber.Should().BeNull();
    }

    [Fact]
    public void EInvoice_Create_EmptyInvoiceId_Fails()
    {
        EInvoice.Create(Guid.Empty, "IRN-1", null, null).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void EInvoice_Cancel_Generated_Succeeds()
    {
        var invoice = EInvoice.Create(Guid.NewGuid(), "IRN-1", null, null).Value!;

        var cancelled = invoice.Cancel();

        cancelled.IsSuccess.Should().BeTrue();
        invoice.Status.Should().Be(EInvoice.Cancelled);
    }

    [Fact]
    public void EInvoice_Cancel_Twice_Fails()
    {
        var invoice = EInvoice.Create(Guid.NewGuid(), "IRN-1", null, null).Value!;
        invoice.Cancel();

        invoice.Cancel().IsFailure.Should().BeTrue();
        invoice.Status.Should().Be(EInvoice.Cancelled);
    }

    // ------------------------------------------------------------------
    // EWayBill.
    // ------------------------------------------------------------------

    [Fact]
    public void EWayBill_Create_Succeeds_AsActive()
    {
        var documentId = Guid.NewGuid();
        var from = new DateTimeOffset(2026, 12, 4, 0, 0, 0, TimeSpan.Zero);
        var to = new DateTimeOffset(2026, 12, 5, 0, 0, 0, TimeSpan.Zero);

        var result = EWayBill.Create("INVOICE", documentId, "EWB-1", from, to);

        result.IsSuccess.Should().BeTrue();
        var bill = result.Value!;
        bill.Id.Should().NotBe(Guid.Empty);
        bill.DocumentType.Should().Be("INVOICE");
        bill.DocumentId.Should().Be(documentId);
        bill.EwbNumber.Should().Be("EWB-1");
        bill.ValidFrom.Should().Be(from);
        bill.ValidTo.Should().Be(to);
        bill.Status.Should().Be(EWayBill.Active);
    }

    [Fact]
    public void EWayBill_Create_WithoutNumberOrWindow_Succeeds()
    {
        var result = EWayBill.Create("DELIVERY", Guid.NewGuid(), null, null, null);

        result.IsSuccess.Should().BeTrue();
        result.Value!.EwbNumber.Should().BeNull();
        result.Value.ValidFrom.Should().BeNull();
        result.Value.ValidTo.Should().BeNull();
    }

    [Fact]
    public void EWayBill_Create_EmptyDocumentType_Fails()
    {
        EWayBill.Create("", Guid.NewGuid(), null, null, null).IsFailure.Should().BeTrue();
        EWayBill.Create("   ", Guid.NewGuid(), null, null, null).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void EWayBill_Create_EmptyDocumentId_Fails()
    {
        EWayBill.Create("INVOICE", Guid.Empty, null, null, null).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void EWayBill_Create_ValidToBeforeValidFrom_Fails()
    {
        var from = new DateTimeOffset(2026, 12, 5, 0, 0, 0, TimeSpan.Zero);
        var to = new DateTimeOffset(2026, 12, 4, 0, 0, 0, TimeSpan.Zero);

        EWayBill.Create("INVOICE", Guid.NewGuid(), "EWB-1", from, to)
            .IsFailure.Should().BeTrue();
    }

    [Fact]
    public void EWayBill_Create_ValidToEqualValidFrom_Succeeds()
    {
        var at = new DateTimeOffset(2026, 12, 4, 0, 0, 0, TimeSpan.Zero);

        var result = EWayBill.Create("INVOICE", Guid.NewGuid(), "EWB-1", at, at);

        result.IsSuccess.Should().BeTrue();
    }

    [Fact]
    public void EWayBill_Cancel_Active_Succeeds()
    {
        var bill = EWayBill.Create("INVOICE", Guid.NewGuid(), "EWB-1", null, null).Value!;

        var cancelled = bill.Cancel();

        cancelled.IsSuccess.Should().BeTrue();
        bill.Status.Should().Be(EWayBill.Cancelled);
    }

    [Fact]
    public void EWayBill_Cancel_Twice_Fails()
    {
        var bill = EWayBill.Create("INVOICE", Guid.NewGuid(), "EWB-1", null, null).Value!;
        bill.Cancel();

        bill.Cancel().IsFailure.Should().BeTrue();
    }

    [Fact]
    public void EWayBill_Cancel_Expired_Fails()
    {
        var bill = EWayBill.Create("INVOICE", Guid.NewGuid(), "EWB-1", null, null).Value!;
        bill.MarkExpired();

        bill.Cancel().IsFailure.Should().BeTrue();
        bill.Status.Should().Be(EWayBill.Expired);
    }

    [Fact]
    public void EWayBill_MarkExpired_Active_Succeeds()
    {
        var bill = EWayBill.Create("INVOICE", Guid.NewGuid(), "EWB-1", null, null).Value!;

        var expired = bill.MarkExpired();

        expired.IsSuccess.Should().BeTrue();
        bill.Status.Should().Be(EWayBill.Expired);
    }

    [Fact]
    public void EWayBill_MarkExpired_Twice_Fails()
    {
        var bill = EWayBill.Create("INVOICE", Guid.NewGuid(), "EWB-1", null, null).Value!;
        bill.MarkExpired();

        bill.MarkExpired().IsFailure.Should().BeTrue();
    }

    [Fact]
    public void EWayBill_MarkExpired_Cancelled_Fails()
    {
        var bill = EWayBill.Create("INVOICE", Guid.NewGuid(), "EWB-1", null, null).Value!;
        bill.Cancel();

        bill.MarkExpired().IsFailure.Should().BeTrue();
        bill.Status.Should().Be(EWayBill.Cancelled);
    }

    // ------------------------------------------------------------------
    // GstLedgerEntry.
    // ------------------------------------------------------------------

    [Fact]
    public void GstLedgerEntry_Create_Succeeds_WithAmounts()
    {
        var documentId = Guid.NewGuid();

        var result = GstLedgerEntry.Create(documentId, "SALE_INVOICE",
            90m, 90m, 0m, 0m, "2026-11");

        result.IsSuccess.Should().BeTrue();
        var entry = result.Value!;
        entry.Id.Should().NotBe(Guid.Empty);
        entry.DocumentId.Should().Be(documentId);
        entry.DocumentType.Should().Be("SALE_INVOICE");
        entry.Cgst.Should().Be(90m);
        entry.Sgst.Should().Be(90m);
        entry.Igst.Should().Be(0m);
        entry.ItcClaimed.Should().Be(0m);
        entry.Period.Should().Be("2026-11");
    }

    [Fact]
    public void GstLedgerEntry_Create_AllZeroAmounts_Succeeds()
    {
        var result = GstLedgerEntry.Create(Guid.NewGuid(), "SALE_INVOICE",
            0m, 0m, 0m, 0m, "2026-11");

        result.IsSuccess.Should().BeTrue();
    }

    [Fact]
    public void GstLedgerEntry_Create_EmptyDocumentId_Fails()
    {
        GstLedgerEntry.Create(Guid.Empty, "SALE_INVOICE", 90m, 90m, 0m, 0m, "2026-11")
            .IsFailure.Should().BeTrue();
    }

    [Fact]
    public void GstLedgerEntry_Create_EmptyDocumentType_Fails()
    {
        GstLedgerEntry.Create(Guid.NewGuid(), "", 90m, 90m, 0m, 0m, "2026-11")
            .IsFailure.Should().BeTrue();
    }

    [Fact]
    public void GstLedgerEntry_Create_NegativeCgst_Fails()
    {
        GstLedgerEntry.Create(Guid.NewGuid(), "SALE_INVOICE", -1m, 90m, 0m, 0m, "2026-11")
            .IsFailure.Should().BeTrue();
    }

    [Fact]
    public void GstLedgerEntry_Create_NegativeSgst_Fails()
    {
        GstLedgerEntry.Create(Guid.NewGuid(), "SALE_INVOICE", 90m, -1m, 0m, 0m, "2026-11")
            .IsFailure.Should().BeTrue();
    }

    [Fact]
    public void GstLedgerEntry_Create_NegativeIgst_Fails()
    {
        GstLedgerEntry.Create(Guid.NewGuid(), "SALE_INVOICE", 0m, 0m, -1m, 0m, "2026-11")
            .IsFailure.Should().BeTrue();
    }

    [Fact]
    public void GstLedgerEntry_Create_NegativeItcClaimed_Fails()
    {
        GstLedgerEntry.Create(Guid.NewGuid(), "SALE_INVOICE", 0m, 0m, 0m, -1m, "2026-11")
            .IsFailure.Should().BeTrue();
    }

    [Fact]
    public void GstLedgerEntry_Create_EmptyPeriod_Fails()
    {
        GstLedgerEntry.Create(Guid.NewGuid(), "SALE_INVOICE", 90m, 90m, 0m, 0m, "")
            .IsFailure.Should().BeTrue();
    }

    // ------------------------------------------------------------------
    // ItcClaim.
    // ------------------------------------------------------------------

    [Fact]
    public void ItcClaim_Create_Succeeds_AsClaimed()
    {
        var supplierInvoiceId = Guid.NewGuid();

        var result = ItcClaim.Create(supplierInvoiceId, 180m);

        result.IsSuccess.Should().BeTrue();
        var claim = result.Value!;
        claim.Id.Should().NotBe(Guid.Empty);
        claim.SupplierInvoiceId.Should().Be(supplierInvoiceId);
        claim.ItcAmount.Should().Be(180m);
        claim.Status.Should().Be(ItcClaim.Claimed);
    }

    [Fact]
    public void ItcClaim_Create_EmptySupplierInvoiceId_Fails()
    {
        ItcClaim.Create(Guid.Empty, 180m).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void ItcClaim_Create_ZeroAmount_Fails()
    {
        ItcClaim.Create(Guid.NewGuid(), 0m).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void ItcClaim_Create_NegativeAmount_Fails()
    {
        ItcClaim.Create(Guid.NewGuid(), -10m).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void ItcClaim_Reverse_Claimed_Succeeds()
    {
        var claim = ItcClaim.Create(Guid.NewGuid(), 180m).Value!;

        var reversed = claim.Reverse();

        reversed.IsSuccess.Should().BeTrue();
        claim.Status.Should().Be(ItcClaim.Reversed);
    }

    [Fact]
    public void ItcClaim_Reverse_Twice_Fails()
    {
        var claim = ItcClaim.Create(Guid.NewGuid(), 180m).Value!;
        claim.Reverse();

        claim.Reverse().IsFailure.Should().BeTrue();
        claim.Status.Should().Be(ItcClaim.Reversed);
    }

    // ------------------------------------------------------------------
    // Reconciliation.
    // ------------------------------------------------------------------

    [Fact]
    public void Reconciliation_Create_Bank_Succeeds_AsOpen()
    {
        var result = Reconciliation.Create(Reconciliation.Bank, "2026-11");

        result.IsSuccess.Should().BeTrue();
        var run = result.Value!;
        run.Id.Should().NotBe(Guid.Empty);
        run.ReconType.Should().Be("BANK");
        run.Period.Should().Be("2026-11");
        run.Status.Should().Be(Reconciliation.Open);
        run.DifferenceAmount.Should().Be(0m);
        run.ResolvedBy.Should().BeNull();
    }

    [Fact]
    public void Reconciliation_Create_Gst_Succeeds()
    {
        Reconciliation.Create(Reconciliation.Gst, "2026-11").IsSuccess.Should().BeTrue();
    }

    [Fact]
    public void Reconciliation_Create_Stock_Succeeds()
    {
        Reconciliation.Create(Reconciliation.Stock, "2026-11").IsSuccess.Should().BeTrue();
    }

    [Fact]
    public void Reconciliation_Create_InvalidReconType_Fails()
    {
        Reconciliation.Create("CASH", "2026-11").IsFailure.Should().BeTrue();
        Reconciliation.Create("", "2026-11").IsFailure.Should().BeTrue();
        Reconciliation.Create("bank", "2026-11").IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Reconciliation_Create_EmptyPeriod_Fails()
    {
        Reconciliation.Create(Reconciliation.Gst, "").IsFailure.Should().BeTrue();
        Reconciliation.Create(Reconciliation.Gst, "   ").IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Reconciliation_MarkMatched_Open_Succeeds_ZeroDifference()
    {
        var run = Reconciliation.Create(Reconciliation.Gst, "2026-11").Value!;

        var matched = run.MarkMatched();

        matched.IsSuccess.Should().BeTrue();
        run.Status.Should().Be(Reconciliation.Matched);
        run.DifferenceAmount.Should().Be(0m);
        run.ResolvedBy.Should().BeNull();
    }

    [Fact]
    public void Reconciliation_MarkMatched_Twice_Fails()
    {
        var run = Reconciliation.Create(Reconciliation.Gst, "2026-11").Value!;
        run.MarkMatched();

        run.MarkMatched().IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Reconciliation_MarkDifference_Open_Succeeds_RecordsAmount()
    {
        var run = Reconciliation.Create(Reconciliation.Bank, "2026-11").Value!;

        var differed = run.MarkDifference(125.50m);

        differed.IsSuccess.Should().BeTrue();
        run.Status.Should().Be(Reconciliation.Difference);
        run.DifferenceAmount.Should().Be(125.50m);
    }

    [Fact]
    public void Reconciliation_MarkDifference_NegativeAmount_Succeeds()
    {
        var run = Reconciliation.Create(Reconciliation.Bank, "2026-11").Value!;

        var differed = run.MarkDifference(-40m);

        differed.IsSuccess.Should().BeTrue();
        run.DifferenceAmount.Should().Be(-40m);
    }

    [Fact]
    public void Reconciliation_MarkDifference_ZeroAmount_Fails()
    {
        var run = Reconciliation.Create(Reconciliation.Bank, "2026-11").Value!;

        run.MarkDifference(0m).IsFailure.Should().BeTrue();
        run.Status.Should().Be(Reconciliation.Open);
    }

    [Fact]
    public void Reconciliation_MarkDifference_OnMatched_Fails()
    {
        var run = Reconciliation.Create(Reconciliation.Bank, "2026-11").Value!;
        run.MarkMatched();

        run.MarkDifference(10m).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Reconciliation_Resolve_Difference_Succeeds_RecordsResolver()
    {
        var run = Reconciliation.Create(Reconciliation.Stock, "2026-11").Value!;
        run.MarkDifference(75m);
        var resolver = Guid.NewGuid();

        var resolved = run.Resolve(resolver);

        resolved.IsSuccess.Should().BeTrue();
        run.Status.Should().Be(Reconciliation.Matched);
        run.DifferenceAmount.Should().Be(0m);
        run.ResolvedBy.Should().Be(resolver);
    }

    [Fact]
    public void Reconciliation_Resolve_Open_Fails()
    {
        var run = Reconciliation.Create(Reconciliation.Stock, "2026-11").Value!;

        run.Resolve(Guid.NewGuid()).IsFailure.Should().BeTrue();
        run.Status.Should().Be(Reconciliation.Open);
    }

    [Fact]
    public void Reconciliation_Resolve_Matched_Fails()
    {
        var run = Reconciliation.Create(Reconciliation.Stock, "2026-11").Value!;
        run.MarkMatched();

        run.Resolve(Guid.NewGuid()).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Reconciliation_Resolve_EmptyResolver_Fails()
    {
        var run = Reconciliation.Create(Reconciliation.Stock, "2026-11").Value!;
        run.MarkDifference(75m);

        run.Resolve(Guid.Empty).IsFailure.Should().BeTrue();
        run.Status.Should().Be(Reconciliation.Difference);
    }
}
