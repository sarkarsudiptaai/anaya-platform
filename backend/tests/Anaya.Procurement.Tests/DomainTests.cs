using Anaya.Procurement.Domain;
using FluentAssertions;
using Xunit;

namespace Anaya.Procurement.Tests;

/// <summary>
/// Pure unit tests for the Procurement domain factories and state machines.
/// No database needed.
///
/// Factory signatures VERIFIED against Anaya.Procurement.Domain (read
/// 2026-12-04 — this file is aligned to the landed layer):
///   Supplier.Create(string code, string name, string? gstin,
///       string? contactJson, string? paymentTerms)
///   PurchaseOrder.Create(string poNumber, Guid supplierId, Guid storeId,
///       DateOnly orderDate, DateOnly? expectedDate, string? idempotencyKey)
///   PurchaseOrderLine.Create(Guid poId, Guid skuId, Guid? uomId,
///       decimal qtyOrdered, decimal unitCost)
///   GoodsReceipt.Create(string grnNumber, Guid poId, Guid storeId,
///       DateOnly receivedDate, string? idempotencyKey)
///   GoodsReceiptLine.Create(Guid grnId, Guid poLineId, Guid skuId,
///       decimal qtyReceived, decimal qtyAccepted, Guid? batchId)
///   SupplierInvoice.Create(string invoiceNumber, Guid supplierId, Guid? poId,
///       DateOnly invoiceDate, decimal amount, decimal taxAmount)
///   SupplierReturn.Create(Guid grnId, Guid storeId, Guid skuId, decimal qty,
///       string reasonCode) — storeId copied from the GRN (L11)
///   ThreeWayMatch.Create(Guid poId, Guid grnId, Guid invoiceId, decimal varianceAmount)
/// Tenant is not a factory argument — the DbContext stamps TenantId on save.
///
/// THE ID FIX: every factory assigns a non-empty Guid in its private
/// constructor, so the outbox row written before SaveChanges carries the real
/// aggregate id. The *_Create_AssignsNonEmptyId tests below are the direct
/// proof — they FAIL against a factory that leaves Id empty. Two creates must
/// also produce distinct ids (no shared/static Guid).
/// </summary>
public sealed class DomainTests
{
    private static readonly DateOnly Today = new(2026, 12, 4);

    // -- Supplier ----------------------------------------------------------

    [Fact]
    public void Supplier_Create_WithValidInput_SucceedsAndIsActive()
    {
        var result = Supplier.Create("SUP-1", "Anaya Wholesale", null, null, "NET 30");

        result.IsSuccess.Should().BeTrue();
        result.Value!.Code.Should().Be("SUP-1");
        result.Value!.Status.Should().Be(Supplier.Active);
    }

    [Fact]
    public void Supplier_Create_WithBlankCode_FailsValidation()
    {
        var result = Supplier.Create("  ", "Anaya Wholesale", null, null, null);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public void Supplier_Create_WithBlankName_FailsValidation()
    {
        var result = Supplier.Create("SUP-1", "", null, null, null);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public void Supplier_Update_WithBlankName_FailsValidation()
    {
        var supplier = Supplier.Create("SUP-1", "Anaya Wholesale", null, null, null).Value!;

        var result = supplier.Update("  ", null, null, null);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public void Supplier_Update_WithValidInput_ChangesName()
    {
        var supplier = Supplier.Create("SUP-1", "Anaya Wholesale", null, null, null).Value!;

        var result = supplier.Update("Anaya Wholesale Ltd", "29ABCDE1234F1Z5", null, "NET 15");

        result.IsSuccess.Should().BeTrue();
        supplier.Name.Should().Be("Anaya Wholesale Ltd");
        supplier.Gstin.Should().Be("29ABCDE1234F1Z5");
    }

    [Fact]
    public void Supplier_Deactivate_SetsInactive()
    {
        var supplier = Supplier.Create("SUP-1", "Anaya Wholesale", null, null, null).Value!;

        supplier.Deactivate();

        supplier.Status.Should().Be(Supplier.Inactive);
    }

    [Fact]
    public void Supplier_Create_AssignsNonEmptyId()
    {
        var result = Supplier.Create("SUP-1", "Anaya Wholesale", null, null, null);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Id.Should().NotBe(Guid.Empty);
    }

    [Fact]
    public void Supplier_Create_TwoCreates_ProduceDistinctIds()
    {
        var first = Supplier.Create("SUP-1", "One", null, null, null).Value!;
        var second = Supplier.Create("SUP-2", "Two", null, null, null).Value!;

        first.Id.Should().NotBe(second.Id);
    }

    // -- PurchaseOrder -----------------------------------------------------

    [Fact]
    public void PurchaseOrder_Create_WithValidInput_SucceedsAsDraftWithZeroTotal()
    {
        var result = PurchaseOrder.Create("PO-2001", Guid.NewGuid(), Guid.NewGuid(),
            Today, null, null);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(PurchaseOrder.Draft);
        result.Value!.TotalAmount.Should().Be(0m);
        result.Value!.ApprovedBy.Should().BeNull();
    }

    [Fact]
    public void PurchaseOrder_Create_WithBlankNumber_FailsValidation()
    {
        var result = PurchaseOrder.Create("  ", Guid.NewGuid(), Guid.NewGuid(), Today, null, null);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public void PurchaseOrder_Create_WithEmptySupplierId_FailsValidation()
    {
        var result = PurchaseOrder.Create("PO-2001", Guid.Empty, Guid.NewGuid(), Today, null, null);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public void PurchaseOrder_Create_WithEmptyStoreId_FailsValidation()
    {
        var result = PurchaseOrder.Create("PO-2001", Guid.NewGuid(), Guid.Empty, Today, null, null);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public void PurchaseOrder_Create_WithDefaultOrderDate_FailsValidation()
    {
        var result = PurchaseOrder.Create("PO-2001", Guid.NewGuid(), Guid.NewGuid(), default, null, null);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public void PurchaseOrder_Create_WithExpectedBeforeOrder_FailsValidation()
    {
        var result = PurchaseOrder.Create("PO-2001", Guid.NewGuid(), Guid.NewGuid(),
            Today, Today.AddDays(-1), null);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public void PurchaseOrder_Approve_RecordsApproverAndStaysDraft()
    {
        var order = PurchaseOrder.Create("PO-2001", Guid.NewGuid(), Guid.NewGuid(), Today, null, null).Value!;
        var approver = Guid.NewGuid();

        var result = order.Approve(approver);

        result.IsSuccess.Should().BeTrue();
        order.ApprovedBy.Should().Be(approver);
        order.Status.Should().Be(PurchaseOrder.Draft);
    }

    [Fact]
    public void PurchaseOrder_Approve_WithEmptyApprover_FailsValidation()
    {
        var order = PurchaseOrder.Create("PO-2001", Guid.NewGuid(), Guid.NewGuid(), Today, null, null).Value!;

        var result = order.Approve(Guid.Empty);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public void PurchaseOrder_Submit_WithoutApproval_FailsValidation()
    {
        var order = PurchaseOrder.Create("PO-2001", Guid.NewGuid(), Guid.NewGuid(), Today, null, null).Value!;

        var result = order.Submit();

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public void PurchaseOrder_Submit_AfterApproval_MovesToSent()
    {
        var order = PurchaseOrder.Create("PO-2001", Guid.NewGuid(), Guid.NewGuid(), Today, null, null).Value!;
        order.Approve(Guid.NewGuid());

        var result = order.Submit();

        result.IsSuccess.Should().BeTrue();
        order.Status.Should().Be(PurchaseOrder.Sent);
    }

    [Fact]
    public void PurchaseOrder_Submit_WhenSent_FailsValidation()
    {
        var order = SentOrder();

        var result = order.Submit();

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public void PurchaseOrder_Cancel_FromDraft_Succeeds()
    {
        var order = PurchaseOrder.Create("PO-2001", Guid.NewGuid(), Guid.NewGuid(), Today, null, null).Value!;

        var result = order.Cancel();

        result.IsSuccess.Should().BeTrue();
        order.Status.Should().Be(PurchaseOrder.Cancelled);
    }

    [Fact]
    public void PurchaseOrder_Cancel_FromSent_Succeeds()
    {
        var order = SentOrder();

        var result = order.Cancel();

        result.IsSuccess.Should().BeTrue();
        order.Status.Should().Be(PurchaseOrder.Cancelled);
    }

    [Fact]
    public void PurchaseOrder_Cancel_FromReceived_FailsValidation()
    {
        var order = SentOrder();
        order.MarkReceived();

        var result = order.Cancel();

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public void PurchaseOrder_MarkPartiallyReceived_FromSent_Succeeds()
    {
        var order = SentOrder();

        var result = order.MarkPartiallyReceived();

        result.IsSuccess.Should().BeTrue();
        order.Status.Should().Be(PurchaseOrder.PartiallyReceived);
    }

    [Fact]
    public void PurchaseOrder_MarkReceived_FromPartiallyReceived_Succeeds()
    {
        var order = SentOrder();
        order.MarkPartiallyReceived();

        var result = order.MarkReceived();

        result.IsSuccess.Should().BeTrue();
        order.Status.Should().Be(PurchaseOrder.Received);
    }

    [Fact]
    public void PurchaseOrder_Close_FromDraft_FailsValidation()
    {
        var order = PurchaseOrder.Create("PO-2001", Guid.NewGuid(), Guid.NewGuid(), Today, null, null).Value!;

        var result = order.Close();

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public void PurchaseOrder_Close_FromReceived_Succeeds()
    {
        var order = SentOrder();
        order.MarkReceived();

        var result = order.Close();

        result.IsSuccess.Should().BeTrue();
        order.Status.Should().Be(PurchaseOrder.Closed);
    }

    [Fact]
    public void PurchaseOrder_RecalculateTotal_SumsLineTotals()
    {
        var order = PurchaseOrder.Create("PO-2001", Guid.NewGuid(), Guid.NewGuid(), Today, null, null).Value!;
        var lines = new[]
        {
            PurchaseOrderLine.Create(order.Id, Guid.NewGuid(), null, 10m, 99m).Value!,
            PurchaseOrderLine.Create(order.Id, Guid.NewGuid(), null, 5m, 165m).Value!,
        };

        order.RecalculateTotal(lines);

        order.TotalAmount.Should().Be(10m * 99m + 5m * 165m);
    }

    [Fact]
    public void PurchaseOrder_Create_AssignsNonEmptyId()
    {
        var result = PurchaseOrder.Create("PO-2001", Guid.NewGuid(), Guid.NewGuid(), Today, null, null);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Id.Should().NotBe(Guid.Empty);
    }

    // -- PurchaseOrderLine -------------------------------------------------

    [Fact]
    public void PurchaseOrderLine_Create_WithValidInput_DerivesLineTotal()
    {
        var result = PurchaseOrderLine.Create(Guid.NewGuid(), Guid.NewGuid(), null, 8m, 99m);

        result.IsSuccess.Should().BeTrue();
        result.Value!.LineTotal.Should().Be(8m * 99m);
        result.Value!.QtyReceived.Should().Be(0m);
        result.Value!.IsFullyReceived.Should().BeFalse();
    }

    [Fact]
    public void PurchaseOrderLine_Create_WithZeroQty_FailsValidation()
    {
        var result = PurchaseOrderLine.Create(Guid.NewGuid(), Guid.NewGuid(), null, 0m, 99m);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public void PurchaseOrderLine_Create_WithNegativeUnitCost_FailsValidation()
    {
        var result = PurchaseOrderLine.Create(Guid.NewGuid(), Guid.NewGuid(), null, 8m, -1m);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public void PurchaseOrderLine_Create_WithEmptySkuId_FailsValidation()
    {
        var result = PurchaseOrderLine.Create(Guid.NewGuid(), Guid.Empty, null, 8m, 99m);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public void PurchaseOrderLine_Receive_Partial_Accumulates()
    {
        var line = PurchaseOrderLine.Create(Guid.NewGuid(), Guid.NewGuid(), null, 10m, 99m).Value!;

        var result = line.Receive(4m);

        result.IsSuccess.Should().BeTrue();
        line.QtyReceived.Should().Be(4m);
        line.IsFullyReceived.Should().BeFalse();
    }

    [Fact]
    public void PurchaseOrderLine_Receive_Full_MarksFullyReceived()
    {
        var line = PurchaseOrderLine.Create(Guid.NewGuid(), Guid.NewGuid(), null, 10m, 99m).Value!;

        var result = line.Receive(10m);

        result.IsSuccess.Should().BeTrue();
        line.IsFullyReceived.Should().BeTrue();
    }

    [Fact]
    public void PurchaseOrderLine_Receive_OverOrdered_FailsValidation()
    {
        var line = PurchaseOrderLine.Create(Guid.NewGuid(), Guid.NewGuid(), null, 10m, 99m).Value!;
        line.Receive(8m);

        var result = line.Receive(3m);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        line.QtyReceived.Should().Be(8m);
    }

    [Fact]
    public void PurchaseOrderLine_Receive_ZeroOrNegative_FailsValidation()
    {
        var line = PurchaseOrderLine.Create(Guid.NewGuid(), Guid.NewGuid(), null, 10m, 99m).Value!;

        line.Receive(0m).IsFailure.Should().BeTrue();
        line.Receive(-2m).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void PurchaseOrderLine_Create_AssignsNonEmptyId()
    {
        var result = PurchaseOrderLine.Create(Guid.NewGuid(), Guid.NewGuid(), null, 8m, 99m);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Id.Should().NotBe(Guid.Empty);
    }

    // -- GoodsReceipt ------------------------------------------------------

    [Fact]
    public void GoodsReceipt_Create_WithValidInput_SucceedsAsDraft()
    {
        var result = GoodsReceipt.Create("GRN-1001", Guid.NewGuid(), Guid.NewGuid(), Today, null);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(GoodsReceipt.Draft);
    }

    [Fact]
    public void GoodsReceipt_Create_WithBlankNumber_FailsValidation()
    {
        var result = GoodsReceipt.Create("  ", Guid.NewGuid(), Guid.NewGuid(), Today, null);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public void GoodsReceipt_Create_WithDefaultDate_FailsValidation()
    {
        var result = GoodsReceipt.Create("GRN-1001", Guid.NewGuid(), Guid.NewGuid(), default, null);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public void GoodsReceipt_SubmitForQc_MovesToQcPending()
    {
        var receipt = GoodsReceipt.Create("GRN-1001", Guid.NewGuid(), Guid.NewGuid(), Today, null).Value!;

        var result = receipt.SubmitForQc();

        result.IsSuccess.Should().BeTrue();
        receipt.Status.Should().Be(GoodsReceipt.QcPending);
    }

    [Fact]
    public void GoodsReceipt_Post_FromDraft_FailsValidation()
    {
        var receipt = GoodsReceipt.Create("GRN-1001", Guid.NewGuid(), Guid.NewGuid(), Today, null).Value!;

        var result = receipt.Post();

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public void GoodsReceipt_Post_FromQcPending_Succeeds()
    {
        var receipt = GoodsReceipt.Create("GRN-1001", Guid.NewGuid(), Guid.NewGuid(), Today, null).Value!;
        receipt.SubmitForQc();

        var result = receipt.Post();

        result.IsSuccess.Should().BeTrue();
        receipt.Status.Should().Be(GoodsReceipt.Posted);
    }

    [Fact]
    public void GoodsReceipt_Reject_FromDraft_Succeeds()
    {
        var receipt = GoodsReceipt.Create("GRN-1001", Guid.NewGuid(), Guid.NewGuid(), Today, null).Value!;

        var result = receipt.Reject();

        result.IsSuccess.Should().BeTrue();
        receipt.Status.Should().Be(GoodsReceipt.Rejected);
    }

    [Fact]
    public void GoodsReceipt_Reject_FromPosted_FailsValidation()
    {
        var receipt = GoodsReceipt.Create("GRN-1001", Guid.NewGuid(), Guid.NewGuid(), Today, null).Value!;
        receipt.SubmitForQc();
        receipt.Post();

        var result = receipt.Reject();

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public void GoodsReceipt_Create_AssignsNonEmptyId()
    {
        var result = GoodsReceipt.Create("GRN-1001", Guid.NewGuid(), Guid.NewGuid(), Today, null);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Id.Should().NotBe(Guid.Empty);
    }

    // -- GoodsReceiptLine --------------------------------------------------

    [Fact]
    public void GoodsReceiptLine_Create_WithValidInput_DerivesRejected()
    {
        var result = GoodsReceiptLine.Create(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 10m, 8m, null);

        result.IsSuccess.Should().BeTrue();
        result.Value!.QtyRejected.Should().Be(2m);
        result.Value!.QcStatus.Should().Be(GoodsReceiptLine.QcPending);
    }

    [Fact]
    public void GoodsReceiptLine_Create_WithAcceptedOverReceived_FailsValidation()
    {
        var result = GoodsReceiptLine.Create(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 10m, 11m, null);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public void GoodsReceiptLine_Create_WithZeroReceived_FailsValidation()
    {
        var result = GoodsReceiptLine.Create(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 0m, 0m, null);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public void GoodsReceiptLine_ApplyQc_Pass_KeepsAccepted()
    {
        var line = GoodsReceiptLine.Create(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 10m, 8m, null).Value!;

        var result = line.ApplyQc(true);

        result.IsSuccess.Should().BeTrue();
        line.QcStatus.Should().Be(GoodsReceiptLine.QcPass);
        line.QtyAccepted.Should().Be(8m);
        line.QtyRejected.Should().Be(2m);
    }

    [Fact]
    public void GoodsReceiptLine_ApplyQc_Fail_RejectsEverything()
    {
        var line = GoodsReceiptLine.Create(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 10m, 8m, null).Value!;

        var result = line.ApplyQc(false);

        result.IsSuccess.Should().BeTrue();
        line.QcStatus.Should().Be(GoodsReceiptLine.QcFail);
        line.QtyAccepted.Should().Be(0m);
        line.QtyRejected.Should().Be(10m);
    }

    [Fact]
    public void GoodsReceiptLine_ApplyQc_Twice_FailsValidation()
    {
        var line = GoodsReceiptLine.Create(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 10m, 8m, null).Value!;
        line.ApplyQc(true);

        var result = line.ApplyQc(true);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public void GoodsReceiptLine_Create_AssignsNonEmptyId()
    {
        var result = GoodsReceiptLine.Create(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 10m, 8m, null);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Id.Should().NotBe(Guid.Empty);
    }

    // -- SupplierInvoice ---------------------------------------------------

    [Fact]
    public void SupplierInvoice_Create_WithValidInput_SucceedsAsReceived()
    {
        var result = SupplierInvoice.Create("INV-SUP-1", Guid.NewGuid(), Guid.NewGuid(), Today, 1780m, 0m);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(SupplierInvoice.Received);
    }

    [Fact]
    public void SupplierInvoice_Create_WithBlankNumber_FailsValidation()
    {
        var result = SupplierInvoice.Create("  ", Guid.NewGuid(), null, Today, 100m, 0m);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public void SupplierInvoice_Create_WithNegativeAmount_FailsValidation()
    {
        var result = SupplierInvoice.Create("INV-1", Guid.NewGuid(), null, Today, -1m, 0m);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public void SupplierInvoice_Create_WithNegativeTax_FailsValidation()
    {
        var result = SupplierInvoice.Create("INV-1", Guid.NewGuid(), null, Today, 100m, -1m);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public void SupplierInvoice_MarkMatched_FromReceived_Succeeds()
    {
        var invoice = SupplierInvoice.Create("INV-1", Guid.NewGuid(), Guid.NewGuid(), Today, 100m, 0m).Value!;

        var result = invoice.MarkMatched();

        result.IsSuccess.Should().BeTrue();
        invoice.Status.Should().Be(SupplierInvoice.Matched);
    }

    [Fact]
    public void SupplierInvoice_MarkMismatched_FromReceived_Succeeds()
    {
        var invoice = SupplierInvoice.Create("INV-1", Guid.NewGuid(), Guid.NewGuid(), Today, 100m, 0m).Value!;

        var result = invoice.MarkMismatched();

        result.IsSuccess.Should().BeTrue();
        invoice.Status.Should().Be(SupplierInvoice.Mismatched);
    }

    [Fact]
    public void SupplierInvoice_Approve_FromReceived_FailsValidation()
    {
        var invoice = SupplierInvoice.Create("INV-1", Guid.NewGuid(), Guid.NewGuid(), Today, 100m, 0m).Value!;

        var result = invoice.Approve();

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public void SupplierInvoice_Approve_FromMismatched_Succeeds()
    {
        var invoice = SupplierInvoice.Create("INV-1", Guid.NewGuid(), Guid.NewGuid(), Today, 100m, 0m).Value!;
        invoice.MarkMismatched();

        var result = invoice.Approve();

        result.IsSuccess.Should().BeTrue();
        invoice.Status.Should().Be(SupplierInvoice.Approved);
    }

    [Fact]
    public void SupplierInvoice_MarkPaid_FromMatched_FailsValidation()
    {
        var invoice = SupplierInvoice.Create("INV-1", Guid.NewGuid(), Guid.NewGuid(), Today, 100m, 0m).Value!;
        invoice.MarkMatched();

        var result = invoice.MarkPaid();

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public void SupplierInvoice_MarkPaid_FromApproved_Succeeds()
    {
        var invoice = SupplierInvoice.Create("INV-1", Guid.NewGuid(), Guid.NewGuid(), Today, 100m, 0m).Value!;
        invoice.MarkMatched();
        invoice.Approve();

        var result = invoice.MarkPaid();

        result.IsSuccess.Should().BeTrue();
        invoice.Status.Should().Be(SupplierInvoice.Paid);
    }

    [Fact]
    public void SupplierInvoice_Create_AssignsNonEmptyId()
    {
        var result = SupplierInvoice.Create("INV-1", Guid.NewGuid(), null, Today, 100m, 0m);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Id.Should().NotBe(Guid.Empty);
    }

    // -- SupplierReturn ----------------------------------------------------

    [Fact]
    public void SupplierReturn_Create_WithValidInput_SucceedsAsDraft()
    {
        var storeId = Guid.NewGuid();
        var result = SupplierReturn.Create(Guid.NewGuid(), storeId, Guid.NewGuid(), 2m, "DAMAGED");

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(SupplierReturn.Draft);
        result.Value!.StoreId.Should().Be(storeId);
    }

    [Fact]
    public void SupplierReturn_Create_WithEmptyStore_FailsValidation()
    {
        // L11: the store copied from the GRN is required — without it the
        // completion event cannot name the store the goods leave.
        var result = SupplierReturn.Create(Guid.NewGuid(), Guid.Empty, Guid.NewGuid(), 2m, "DAMAGED");

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public void SupplierReturn_Create_WithZeroQty_FailsValidation()
    {
        var result = SupplierReturn.Create(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 0m, "DAMAGED");

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public void SupplierReturn_Create_WithBlankReason_FailsValidation()
    {
        var result = SupplierReturn.Create(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 2m, "  ");

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public void SupplierReturn_Approve_FromDraft_Succeeds()
    {
        var supplierReturn = SupplierReturn.Create(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 2m, "DAMAGED").Value!;

        var result = supplierReturn.Approve();

        result.IsSuccess.Should().BeTrue();
        supplierReturn.Status.Should().Be(SupplierReturn.Approved);
    }

    [Fact]
    public void SupplierReturn_Complete_FromDraft_FailsValidation()
    {
        var supplierReturn = SupplierReturn.Create(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 2m, "DAMAGED").Value!;

        var result = supplierReturn.Complete();

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public void SupplierReturn_Complete_FromApproved_Succeeds()
    {
        var supplierReturn = SupplierReturn.Create(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 2m, "DAMAGED").Value!;
        supplierReturn.Approve();

        var result = supplierReturn.Complete();

        result.IsSuccess.Should().BeTrue();
        supplierReturn.Status.Should().Be(SupplierReturn.Completed);
    }

    [Fact]
    public void SupplierReturn_Create_AssignsNonEmptyId()
    {
        var result = SupplierReturn.Create(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 2m, "DAMAGED");

        result.IsSuccess.Should().BeTrue();
        result.Value!.Id.Should().NotBe(Guid.Empty);
    }

    // -- ThreeWayMatch -----------------------------------------------------

    [Fact]
    public void ThreeWayMatch_Create_WithZeroVariance_IsMatched()
    {
        var result = ThreeWayMatch.Create(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 0m);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(ThreeWayMatch.Matched);
        result.Value!.IsResolved.Should().BeFalse();
    }

    [Fact]
    public void ThreeWayMatch_Create_WithVariance_IsMismatch()
    {
        var result = ThreeWayMatch.Create(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 25m);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(ThreeWayMatch.Mismatch);
        result.Value!.VarianceAmount.Should().Be(25m);
    }

    [Fact]
    public void ThreeWayMatch_Create_WithEmptyIds_FailsValidation()
    {
        var result = ThreeWayMatch.Create(Guid.Empty, Guid.NewGuid(), Guid.NewGuid(), 0m);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public void ThreeWayMatch_Resolve_Matched_FailsValidation()
    {
        var match = ThreeWayMatch.Create(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 0m).Value!;

        var result = match.Resolve(Guid.NewGuid());

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public void ThreeWayMatch_Resolve_Mismatch_RecordsResolver()
    {
        var match = ThreeWayMatch.Create(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 25m).Value!;
        var resolver = Guid.NewGuid();

        var result = match.Resolve(resolver);

        result.IsSuccess.Should().BeTrue();
        match.ResolvedBy.Should().Be(resolver);
        match.IsResolved.Should().BeTrue();
        match.Status.Should().Be(ThreeWayMatch.Mismatch);
    }

    [Fact]
    public void ThreeWayMatch_Resolve_Twice_FailsValidation()
    {
        var match = ThreeWayMatch.Create(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 25m).Value!;
        match.Resolve(Guid.NewGuid());

        var result = match.Resolve(Guid.NewGuid());

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public void ThreeWayMatch_Resolve_WithEmptyResolver_FailsValidation()
    {
        var match = ThreeWayMatch.Create(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 25m).Value!;

        var result = match.Resolve(Guid.Empty);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public void ThreeWayMatch_Create_AssignsNonEmptyId()
    {
        var result = ThreeWayMatch.Create(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 0m);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Id.Should().NotBe(Guid.Empty);
    }

    [Fact]
    public void ThreeWayMatch_Create_TwoCreates_ProduceDistinctIds()
    {
        var first = ThreeWayMatch.Create(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 0m).Value!;
        var second = ThreeWayMatch.Create(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 0m).Value!;

        first.Id.Should().NotBe(second.Id);
    }

    // -- helpers -----------------------------------------------------------

    private static PurchaseOrder SentOrder()
    {
        var order = PurchaseOrder.Create("PO-2001", Guid.NewGuid(), Guid.NewGuid(), Today, null, null).Value!;
        order.Approve(Guid.NewGuid());
        order.Submit();
        return order;
    }
}
