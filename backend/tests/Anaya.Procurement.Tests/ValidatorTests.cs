using Anaya.Procurement.Application;
using Anaya.Procurement.Application.Commands.GoodsReceipts;
using Anaya.Procurement.Application.Commands.PurchaseOrders;
using Anaya.Procurement.Application.Commands.SupplierInvoices;
using Anaya.Procurement.Application.Commands.SupplierReturns;
using Anaya.Procurement.Application.Commands.Suppliers;
using Anaya.Procurement.Application.Commands.ThreeWayMatches;
using Anaya.Procurement.Application.Queries.GoodsReceipts;
using Anaya.Procurement.Application.Queries.PurchaseOrders;
using Anaya.Procurement.Application.Queries.SupplierInvoices;
using Anaya.Procurement.Application.Queries.SupplierReturns;
using Anaya.Procurement.Application.Queries.Suppliers;
using Anaya.Procurement.Application.Queries.ThreeWayMatches;
using Anaya.Shared.Kernel;
using FluentAssertions;
using Xunit;

namespace Anaya.Procurement.Tests;

/// <summary>
/// Pure unit tests for the FluentValidation validators, one per command and
/// query. Validators are exercised directly (Validate(command)); in the
/// running service the ValidationBehavior pipeline (blueprint section 4) is
/// what guarantees they run before any handler logic. No database needed.
///
/// VERIFIED validator surface (read from Anaya.Procurement.Application on
/// 2026-12-04): one validator per command/query, same file as its
/// command/query, named {Command}Validator / {Query}Validator. Commands
/// wrap a *Request record, so rules on request fields report their
/// PropertyName as "Request.&lt;field&gt;" (e.g. "Request.PoNumber") — that
/// is the name these tests assert for nested rules; top-level ids
/// (PurchaseOrderId, GoodsReceiptId, ...) and paging ("Paging.Page",
/// "Paging.PageSize") keep their own names. RuleForEach line rules report
/// "Request.Lines[0].&lt;field&gt;". Uniqueness is NOT a validator rule —
/// the handler checks it against the repository (blueprint section 5).
/// </summary>
public sealed class ValidatorTests
{
    private static readonly DateOnly Today = new(2026, 12, 4);

    // -- Supplier commands -------------------------------------------------

    [Fact]
    public void CreateSupplier_Valid_Passes()
    {
        var validator = new CreateSupplierCommandValidator();

        var result = validator.Validate(new CreateSupplierCommand(
            new CreateSupplierRequest("SUP-1", "Anaya Wholesale", null, null, "NET 30")));

        result.IsValid.Should().BeTrue();
        result.Errors.Should().BeEmpty();
    }

    [Fact]
    public void CreateSupplier_BlankCode_FailsOnCode()
    {
        var validator = new CreateSupplierCommandValidator();

        var result = validator.Validate(new CreateSupplierCommand(
            new CreateSupplierRequest("  ", "Anaya Wholesale", null, null, null)));

        result.IsValid.Should().BeFalse();
        result.Errors.Select(e => e.PropertyName).Should().Contain("Request.Code");
    }

    [Fact]
    public void UpdateSupplier_Valid_Passes()
    {
        var validator = new UpdateSupplierCommandValidator();

        var result = validator.Validate(new UpdateSupplierCommand(
            Guid.NewGuid(), new UpdateSupplierRequest("Anaya Wholesale Ltd", null, null, null)));

        result.IsValid.Should().BeTrue();
        result.Errors.Should().BeEmpty();
    }

    [Fact]
    public void UpdateSupplier_BlankName_FailsOnName()
    {
        var validator = new UpdateSupplierCommandValidator();

        var result = validator.Validate(new UpdateSupplierCommand(
            Guid.NewGuid(), new UpdateSupplierRequest("  ", null, null, null)));

        result.IsValid.Should().BeFalse();
        result.Errors.Select(e => e.PropertyName).Should().Contain("Request.Name");
    }

    [Fact]
    public void DeactivateSupplier_Valid_Passes()
    {
        var validator = new DeactivateSupplierCommandValidator();

        var result = validator.Validate(new DeactivateSupplierCommand(Guid.NewGuid()));

        result.IsValid.Should().BeTrue();
        result.Errors.Should().BeEmpty();
    }

    [Fact]
    public void DeactivateSupplier_EmptyId_FailsOnSupplierId()
    {
        var validator = new DeactivateSupplierCommandValidator();

        var result = validator.Validate(new DeactivateSupplierCommand(Guid.Empty));

        result.IsValid.Should().BeFalse();
        result.Errors.Select(e => e.PropertyName).Should().Contain("SupplierId");
    }

    [Fact]
    public void DeleteSupplier_Valid_Passes()
    {
        var validator = new DeleteSupplierCommandValidator();

        var result = validator.Validate(new DeleteSupplierCommand(Guid.NewGuid()));

        result.IsValid.Should().BeTrue();
        result.Errors.Should().BeEmpty();
    }

    [Fact]
    public void DeleteSupplier_EmptyId_FailsOnSupplierId()
    {
        var validator = new DeleteSupplierCommandValidator();

        var result = validator.Validate(new DeleteSupplierCommand(Guid.Empty));

        result.IsValid.Should().BeFalse();
        result.Errors.Select(e => e.PropertyName).Should().Contain("SupplierId");
    }

    // -- PurchaseOrder commands --------------------------------------------

    [Fact]
    public void CreatePurchaseOrder_Valid_Passes()
    {
        var validator = new CreatePurchaseOrderCommandValidator();

        var result = validator.Validate(new CreatePurchaseOrderCommand(
            new CreatePurchaseOrderRequest("PO-2001", Guid.NewGuid(), Guid.NewGuid(), Today, null, null,
                new[] { new CreatePurchaseOrderLineItem(Guid.NewGuid(), null, 10m, 99m) })));

        result.IsValid.Should().BeTrue();
        result.Errors.Should().BeEmpty();
    }

    [Fact]
    public void CreatePurchaseOrder_BlankPoNumber_FailsOnPoNumber()
    {
        var validator = new CreatePurchaseOrderCommandValidator();

        var result = validator.Validate(new CreatePurchaseOrderCommand(
            new CreatePurchaseOrderRequest("  ", Guid.NewGuid(), Guid.NewGuid(), Today, null, null,
                new[] { new CreatePurchaseOrderLineItem(Guid.NewGuid(), null, 10m, 99m) })));

        result.IsValid.Should().BeFalse();
        result.Errors.Select(e => e.PropertyName).Should().Contain("Request.PoNumber");
    }

    [Fact]
    public void UpdatePurchaseOrder_Valid_Passes()
    {
        var validator = new UpdatePurchaseOrderCommandValidator();

        var result = validator.Validate(new UpdatePurchaseOrderCommand(
            Guid.NewGuid(), new UpdatePurchaseOrderRequest(Today, Today.AddDays(7),
                new[] { new CreatePurchaseOrderLineItem(Guid.NewGuid(), null, 5m, 165m) })));

        result.IsValid.Should().BeTrue();
        result.Errors.Should().BeEmpty();
    }

    [Fact]
    public void UpdatePurchaseOrder_ExpectedBeforeOrder_FailsOnExpectedDate()
    {
        var validator = new UpdatePurchaseOrderCommandValidator();

        var result = validator.Validate(new UpdatePurchaseOrderCommand(
            Guid.NewGuid(), new UpdatePurchaseOrderRequest(Today, Today.AddDays(-1),
                new[] { new CreatePurchaseOrderLineItem(Guid.NewGuid(), null, 5m, 165m) })));

        result.IsValid.Should().BeFalse();
        result.Errors.Select(e => e.PropertyName).Should().Contain("Request.ExpectedDate");
    }

    [Fact]
    public void ApprovePurchaseOrder_Valid_Passes()
    {
        var validator = new ApprovePurchaseOrderCommandValidator();

        var result = validator.Validate(new ApprovePurchaseOrderCommand(Guid.NewGuid(), Guid.NewGuid()));

        result.IsValid.Should().BeTrue();
        result.Errors.Should().BeEmpty();
    }

    [Fact]
    public void ApprovePurchaseOrder_EmptyApprover_FailsOnApprovedBy()
    {
        var validator = new ApprovePurchaseOrderCommandValidator();

        var result = validator.Validate(new ApprovePurchaseOrderCommand(Guid.NewGuid(), Guid.Empty));

        result.IsValid.Should().BeFalse();
        result.Errors.Select(e => e.PropertyName).Should().Contain("ApprovedBy");
    }

    [Fact]
    public void SubmitPurchaseOrder_Valid_Passes()
    {
        var validator = new SubmitPurchaseOrderCommandValidator();

        var result = validator.Validate(new SubmitPurchaseOrderCommand(Guid.NewGuid()));

        result.IsValid.Should().BeTrue();
        result.Errors.Should().BeEmpty();
    }

    [Fact]
    public void SubmitPurchaseOrder_EmptyId_FailsOnPurchaseOrderId()
    {
        var validator = new SubmitPurchaseOrderCommandValidator();

        var result = validator.Validate(new SubmitPurchaseOrderCommand(Guid.Empty));

        result.IsValid.Should().BeFalse();
        result.Errors.Select(e => e.PropertyName).Should().Contain("PurchaseOrderId");
    }

    [Fact]
    public void CancelPurchaseOrder_Valid_Passes()
    {
        var validator = new CancelPurchaseOrderCommandValidator();

        var result = validator.Validate(new CancelPurchaseOrderCommand(Guid.NewGuid()));

        result.IsValid.Should().BeTrue();
        result.Errors.Should().BeEmpty();
    }

    [Fact]
    public void CancelPurchaseOrder_EmptyId_FailsOnPurchaseOrderId()
    {
        var validator = new CancelPurchaseOrderCommandValidator();

        var result = validator.Validate(new CancelPurchaseOrderCommand(Guid.Empty));

        result.IsValid.Should().BeFalse();
        result.Errors.Select(e => e.PropertyName).Should().Contain("PurchaseOrderId");
    }

    [Fact]
    public void ClosePurchaseOrder_Valid_Passes()
    {
        var validator = new ClosePurchaseOrderCommandValidator();

        var result = validator.Validate(new ClosePurchaseOrderCommand(Guid.NewGuid()));

        result.IsValid.Should().BeTrue();
        result.Errors.Should().BeEmpty();
    }

    [Fact]
    public void ClosePurchaseOrder_EmptyId_FailsOnPurchaseOrderId()
    {
        var validator = new ClosePurchaseOrderCommandValidator();

        var result = validator.Validate(new ClosePurchaseOrderCommand(Guid.Empty));

        result.IsValid.Should().BeFalse();
        result.Errors.Select(e => e.PropertyName).Should().Contain("PurchaseOrderId");
    }

    // -- GoodsReceipt commands ---------------------------------------------

    [Fact]
    public void CreateGoodsReceipt_Valid_Passes()
    {
        var validator = new CreateGoodsReceiptCommandValidator();

        var result = validator.Validate(new CreateGoodsReceiptCommand(
            new CreateGoodsReceiptRequest("GRN-1001", Guid.NewGuid(), Guid.NewGuid(), Today, null,
                new[] { new CreateGoodsReceiptLineItem(Guid.NewGuid(), Guid.NewGuid(), 8m, 8m, null) })));

        result.IsValid.Should().BeTrue();
        result.Errors.Should().BeEmpty();
    }

    [Fact]
    public void CreateGoodsReceipt_AcceptedOverReceived_FailsOnLineQtyAccepted()
    {
        var validator = new CreateGoodsReceiptCommandValidator();

        var result = validator.Validate(new CreateGoodsReceiptCommand(
            new CreateGoodsReceiptRequest("GRN-1001", Guid.NewGuid(), Guid.NewGuid(), Today, null,
                new[] { new CreateGoodsReceiptLineItem(Guid.NewGuid(), Guid.NewGuid(), 8m, 9m, null) })));

        result.IsValid.Should().BeFalse();
        result.Errors.Select(e => e.PropertyName).Should().Contain("Request.Lines[0].QtyAccepted");
    }

    [Fact]
    public void UpdateGoodsReceipt_Valid_Passes()
    {
        var validator = new UpdateGoodsReceiptCommandValidator();

        var result = validator.Validate(new UpdateGoodsReceiptCommand(
            Guid.NewGuid(), new CreateGoodsReceiptRequest("GRN-1001", Guid.NewGuid(), Guid.NewGuid(), Today, null,
                new[] { new CreateGoodsReceiptLineItem(Guid.NewGuid(), Guid.NewGuid(), 5m, 5m, null) })));

        result.IsValid.Should().BeTrue();
        result.Errors.Should().BeEmpty();
    }

    [Fact]
    public void UpdateGoodsReceipt_EmptyLines_FailsOnLines()
    {
        var validator = new UpdateGoodsReceiptCommandValidator();

        var result = validator.Validate(new UpdateGoodsReceiptCommand(
            Guid.NewGuid(), new CreateGoodsReceiptRequest("GRN-1001", Guid.NewGuid(), Guid.NewGuid(), Today, null,
                Array.Empty<CreateGoodsReceiptLineItem>())));

        result.IsValid.Should().BeFalse();
        result.Errors.Select(e => e.PropertyName).Should().Contain("Request.Lines");
    }

    [Fact]
    public void SubmitGoodsReceiptForQc_Valid_Passes()
    {
        var validator = new SubmitGoodsReceiptForQcCommandValidator();

        var result = validator.Validate(new SubmitGoodsReceiptForQcCommand(Guid.NewGuid()));

        result.IsValid.Should().BeTrue();
        result.Errors.Should().BeEmpty();
    }

    [Fact]
    public void SubmitGoodsReceiptForQc_EmptyId_FailsOnGoodsReceiptId()
    {
        var validator = new SubmitGoodsReceiptForQcCommandValidator();

        var result = validator.Validate(new SubmitGoodsReceiptForQcCommand(Guid.Empty));

        result.IsValid.Should().BeFalse();
        result.Errors.Select(e => e.PropertyName).Should().Contain("GoodsReceiptId");
    }

    [Fact]
    public void RecordGoodsReceiptQc_Valid_Passes()
    {
        var validator = new RecordGoodsReceiptQcCommandValidator();

        var result = validator.Validate(new RecordGoodsReceiptQcCommand(Guid.NewGuid(), Guid.NewGuid(), true));

        result.IsValid.Should().BeTrue();
        result.Errors.Should().BeEmpty();
    }

    [Fact]
    public void RecordGoodsReceiptQc_EmptyLineId_FailsOnGoodsReceiptLineId()
    {
        var validator = new RecordGoodsReceiptQcCommandValidator();

        var result = validator.Validate(new RecordGoodsReceiptQcCommand(Guid.NewGuid(), Guid.Empty, true));

        result.IsValid.Should().BeFalse();
        result.Errors.Select(e => e.PropertyName).Should().Contain("GoodsReceiptLineId");
    }

    [Fact]
    public void PostGoodsReceipt_Valid_Passes()
    {
        var validator = new PostGoodsReceiptCommandValidator();

        var result = validator.Validate(new PostGoodsReceiptCommand(Guid.NewGuid()));

        result.IsValid.Should().BeTrue();
        result.Errors.Should().BeEmpty();
    }

    [Fact]
    public void PostGoodsReceipt_EmptyId_FailsOnGoodsReceiptId()
    {
        var validator = new PostGoodsReceiptCommandValidator();

        var result = validator.Validate(new PostGoodsReceiptCommand(Guid.Empty));

        result.IsValid.Should().BeFalse();
        result.Errors.Select(e => e.PropertyName).Should().Contain("GoodsReceiptId");
    }

    [Fact]
    public void RejectGoodsReceipt_Valid_Passes()
    {
        var validator = new RejectGoodsReceiptCommandValidator();

        var result = validator.Validate(new RejectGoodsReceiptCommand(Guid.NewGuid()));

        result.IsValid.Should().BeTrue();
        result.Errors.Should().BeEmpty();
    }

    [Fact]
    public void RejectGoodsReceipt_EmptyId_FailsOnGoodsReceiptId()
    {
        var validator = new RejectGoodsReceiptCommandValidator();

        var result = validator.Validate(new RejectGoodsReceiptCommand(Guid.Empty));

        result.IsValid.Should().BeFalse();
        result.Errors.Select(e => e.PropertyName).Should().Contain("GoodsReceiptId");
    }

    // -- SupplierInvoice commands ------------------------------------------

    [Fact]
    public void CreateSupplierInvoice_Valid_Passes()
    {
        var validator = new CreateSupplierInvoiceCommandValidator();

        var result = validator.Validate(new CreateSupplierInvoiceCommand(
            new CreateSupplierInvoiceRequest("INV-SUP-1", Guid.NewGuid(), null, Today, 1780m, 0m)));

        result.IsValid.Should().BeTrue();
        result.Errors.Should().BeEmpty();
    }

    [Fact]
    public void CreateSupplierInvoice_NegativeAmount_FailsOnAmount()
    {
        var validator = new CreateSupplierInvoiceCommandValidator();

        var result = validator.Validate(new CreateSupplierInvoiceCommand(
            new CreateSupplierInvoiceRequest("INV-SUP-1", Guid.NewGuid(), null, Today, -1m, 0m)));

        result.IsValid.Should().BeFalse();
        result.Errors.Select(e => e.PropertyName).Should().Contain("Request.Amount");
    }

    [Fact]
    public void MatchSupplierInvoice_Valid_Passes()
    {
        var validator = new MatchSupplierInvoiceCommandValidator();

        var result = validator.Validate(new MatchSupplierInvoiceCommand(
            Guid.NewGuid(), new MatchSupplierInvoiceRequest(Guid.NewGuid())));

        result.IsValid.Should().BeTrue();
        result.Errors.Should().BeEmpty();
    }

    [Fact]
    public void MatchSupplierInvoice_EmptyGrnId_FailsOnGrnId()
    {
        var validator = new MatchSupplierInvoiceCommandValidator();

        var result = validator.Validate(new MatchSupplierInvoiceCommand(
            Guid.NewGuid(), new MatchSupplierInvoiceRequest(Guid.Empty)));

        result.IsValid.Should().BeFalse();
        result.Errors.Select(e => e.PropertyName).Should().Contain("Request.GrnId");
    }

    [Fact]
    public void ApproveSupplierInvoice_Valid_Passes()
    {
        var validator = new ApproveSupplierInvoiceCommandValidator();

        var result = validator.Validate(new ApproveSupplierInvoiceCommand(Guid.NewGuid()));

        result.IsValid.Should().BeTrue();
        result.Errors.Should().BeEmpty();
    }

    [Fact]
    public void ApproveSupplierInvoice_EmptyId_FailsOnInvoiceId()
    {
        var validator = new ApproveSupplierInvoiceCommandValidator();

        var result = validator.Validate(new ApproveSupplierInvoiceCommand(Guid.Empty));

        result.IsValid.Should().BeFalse();
        result.Errors.Select(e => e.PropertyName).Should().Contain("InvoiceId");
    }

    [Fact]
    public void MarkSupplierInvoicePaid_Valid_Passes()
    {
        var validator = new MarkSupplierInvoicePaidCommandValidator();

        var result = validator.Validate(new MarkSupplierInvoicePaidCommand(Guid.NewGuid()));

        result.IsValid.Should().BeTrue();
        result.Errors.Should().BeEmpty();
    }

    [Fact]
    public void MarkSupplierInvoicePaid_EmptyId_FailsOnInvoiceId()
    {
        var validator = new MarkSupplierInvoicePaidCommandValidator();

        var result = validator.Validate(new MarkSupplierInvoicePaidCommand(Guid.Empty));

        result.IsValid.Should().BeFalse();
        result.Errors.Select(e => e.PropertyName).Should().Contain("InvoiceId");
    }

    // -- SupplierReturn commands -------------------------------------------

    [Fact]
    public void CreateSupplierReturn_Valid_Passes()
    {
        var validator = new CreateSupplierReturnCommandValidator();

        var result = validator.Validate(new CreateSupplierReturnCommand(
            new CreateSupplierReturnRequest(Guid.NewGuid(), Guid.NewGuid(), 2m, "DAMAGED")));

        result.IsValid.Should().BeTrue();
        result.Errors.Should().BeEmpty();
    }

    [Fact]
    public void CreateSupplierReturn_ZeroQty_FailsOnQty()
    {
        var validator = new CreateSupplierReturnCommandValidator();

        var result = validator.Validate(new CreateSupplierReturnCommand(
            new CreateSupplierReturnRequest(Guid.NewGuid(), Guid.NewGuid(), 0m, "DAMAGED")));

        result.IsValid.Should().BeFalse();
        result.Errors.Select(e => e.PropertyName).Should().Contain("Request.Qty");
    }

    [Fact]
    public void ApproveSupplierReturn_Valid_Passes()
    {
        var validator = new ApproveSupplierReturnCommandValidator();

        var result = validator.Validate(new ApproveSupplierReturnCommand(Guid.NewGuid()));

        result.IsValid.Should().BeTrue();
        result.Errors.Should().BeEmpty();
    }

    [Fact]
    public void ApproveSupplierReturn_EmptyId_FailsOnSupplierReturnId()
    {
        var validator = new ApproveSupplierReturnCommandValidator();

        var result = validator.Validate(new ApproveSupplierReturnCommand(Guid.Empty));

        result.IsValid.Should().BeFalse();
        result.Errors.Select(e => e.PropertyName).Should().Contain("SupplierReturnId");
    }

    [Fact]
    public void CompleteSupplierReturn_Valid_Passes()
    {
        var validator = new CompleteSupplierReturnCommandValidator();

        var result = validator.Validate(new CompleteSupplierReturnCommand(Guid.NewGuid()));

        result.IsValid.Should().BeTrue();
        result.Errors.Should().BeEmpty();
    }

    [Fact]
    public void CompleteSupplierReturn_EmptyId_FailsOnSupplierReturnId()
    {
        var validator = new CompleteSupplierReturnCommandValidator();

        var result = validator.Validate(new CompleteSupplierReturnCommand(Guid.Empty));

        result.IsValid.Should().BeFalse();
        result.Errors.Select(e => e.PropertyName).Should().Contain("SupplierReturnId");
    }

    // -- ThreeWayMatch commands --------------------------------------------

    [Fact]
    public void ResolveThreeWayMismatch_Valid_Passes()
    {
        var validator = new ResolveThreeWayMismatchCommandValidator();

        var result = validator.Validate(new ResolveThreeWayMismatchCommand(Guid.NewGuid(), Guid.NewGuid()));

        result.IsValid.Should().BeTrue();
        result.Errors.Should().BeEmpty();
    }

    [Fact]
    public void ResolveThreeWayMismatch_EmptyResolver_FailsOnResolvedBy()
    {
        var validator = new ResolveThreeWayMismatchCommandValidator();

        var result = validator.Validate(new ResolveThreeWayMismatchCommand(Guid.NewGuid(), Guid.Empty));

        result.IsValid.Should().BeFalse();
        result.Errors.Select(e => e.PropertyName).Should().Contain("ResolvedBy");
    }

    // -- Queries -------------------------------------------------------------

    [Fact]
    public void GetSupplierById_Valid_Passes()
    {
        var validator = new GetSupplierByIdQueryValidator();

        var result = validator.Validate(new GetSupplierByIdQuery(Guid.NewGuid()));

        result.IsValid.Should().BeTrue();
        result.Errors.Should().BeEmpty();
    }

    [Fact]
    public void GetSupplierById_EmptyId_FailsOnSupplierId()
    {
        var validator = new GetSupplierByIdQueryValidator();

        var result = validator.Validate(new GetSupplierByIdQuery(Guid.Empty));

        result.IsValid.Should().BeFalse();
        result.Errors.Select(e => e.PropertyName).Should().Contain("SupplierId");
    }

    [Fact]
    public void ListSuppliers_Valid_Passes()
    {
        var validator = new ListSuppliersQueryValidator();

        var result = validator.Validate(new ListSuppliersQuery(new PaginationParams(1, 20), null, null));

        result.IsValid.Should().BeTrue();
        result.Errors.Should().BeEmpty();
    }

    [Fact]
    public void ListSuppliers_BadStatus_FailsOnStatus()
    {
        var validator = new ListSuppliersQueryValidator();

        var result = validator.Validate(new ListSuppliersQuery(new PaginationParams(1, 20), null, "BOGUS"));

        result.IsValid.Should().BeFalse();
        result.Errors.Select(e => e.PropertyName).Should().Contain("Status");
    }

    [Fact]
    public void GetPurchaseOrderById_Valid_Passes()
    {
        var validator = new GetPurchaseOrderByIdQueryValidator();

        var result = validator.Validate(new GetPurchaseOrderByIdQuery(Guid.NewGuid()));

        result.IsValid.Should().BeTrue();
        result.Errors.Should().BeEmpty();
    }

    [Fact]
    public void GetPurchaseOrderById_EmptyId_FailsOnPurchaseOrderId()
    {
        var validator = new GetPurchaseOrderByIdQueryValidator();

        var result = validator.Validate(new GetPurchaseOrderByIdQuery(Guid.Empty));

        result.IsValid.Should().BeFalse();
        result.Errors.Select(e => e.PropertyName).Should().Contain("PurchaseOrderId");
    }

    [Fact]
    public void ListPurchaseOrders_Valid_Passes()
    {
        var validator = new ListPurchaseOrdersQueryValidator();

        var result = validator.Validate(new ListPurchaseOrdersQuery(new PaginationParams(1, 20), null, null, null, null));

        result.IsValid.Should().BeTrue();
        result.Errors.Should().BeEmpty();
    }

    [Fact]
    public void ListPurchaseOrders_PageZero_FailsOnPage()
    {
        var validator = new ListPurchaseOrdersQueryValidator();

        var result = validator.Validate(new ListPurchaseOrdersQuery(new PaginationParams(0, 20), null, null, null, null));

        result.IsValid.Should().BeFalse();
        result.Errors.Select(e => e.PropertyName).Should().Contain("Paging.Page");
    }

    [Fact]
    public void GetGoodsReceiptById_Valid_Passes()
    {
        var validator = new GetGoodsReceiptByIdQueryValidator();

        var result = validator.Validate(new GetGoodsReceiptByIdQuery(Guid.NewGuid()));

        result.IsValid.Should().BeTrue();
        result.Errors.Should().BeEmpty();
    }

    [Fact]
    public void GetGoodsReceiptById_EmptyId_FailsOnGoodsReceiptId()
    {
        var validator = new GetGoodsReceiptByIdQueryValidator();

        var result = validator.Validate(new GetGoodsReceiptByIdQuery(Guid.Empty));

        result.IsValid.Should().BeFalse();
        result.Errors.Select(e => e.PropertyName).Should().Contain("GoodsReceiptId");
    }

    [Fact]
    public void ListGoodsReceipts_Valid_Passes()
    {
        var validator = new ListGoodsReceiptsQueryValidator();

        var result = validator.Validate(new ListGoodsReceiptsQuery(new PaginationParams(1, 20), null, null, null, null));

        result.IsValid.Should().BeTrue();
        result.Errors.Should().BeEmpty();
    }

    [Fact]
    public void ListGoodsReceipts_PageSizeTooLarge_FailsOnPageSize()
    {
        var validator = new ListGoodsReceiptsQueryValidator();

        var result = validator.Validate(new ListGoodsReceiptsQuery(new PaginationParams(1, 101), null, null, null, null));

        result.IsValid.Should().BeFalse();
        result.Errors.Select(e => e.PropertyName).Should().Contain("Paging.PageSize");
    }

    [Fact]
    public void GetSupplierInvoiceById_Valid_Passes()
    {
        var validator = new GetSupplierInvoiceByIdQueryValidator();

        var result = validator.Validate(new GetSupplierInvoiceByIdQuery(Guid.NewGuid()));

        result.IsValid.Should().BeTrue();
        result.Errors.Should().BeEmpty();
    }

    [Fact]
    public void GetSupplierInvoiceById_EmptyId_FailsOnInvoiceId()
    {
        var validator = new GetSupplierInvoiceByIdQueryValidator();

        var result = validator.Validate(new GetSupplierInvoiceByIdQuery(Guid.Empty));

        result.IsValid.Should().BeFalse();
        result.Errors.Select(e => e.PropertyName).Should().Contain("InvoiceId");
    }

    [Fact]
    public void ListSupplierInvoices_Valid_Passes()
    {
        var validator = new ListSupplierInvoicesQueryValidator();

        var result = validator.Validate(new ListSupplierInvoicesQuery(new PaginationParams(1, 20), null, null, null, null));

        result.IsValid.Should().BeTrue();
        result.Errors.Should().BeEmpty();
    }

    [Fact]
    public void ListSupplierInvoices_BadStatus_FailsOnStatus()
    {
        var validator = new ListSupplierInvoicesQueryValidator();

        var result = validator.Validate(new ListSupplierInvoicesQuery(new PaginationParams(1, 20), null, null, "BOGUS", null));

        result.IsValid.Should().BeFalse();
        result.Errors.Select(e => e.PropertyName).Should().Contain("Status");
    }

    [Fact]
    public void GetSupplierReturnById_Valid_Passes()
    {
        var validator = new GetSupplierReturnByIdQueryValidator();

        var result = validator.Validate(new GetSupplierReturnByIdQuery(Guid.NewGuid()));

        result.IsValid.Should().BeTrue();
        result.Errors.Should().BeEmpty();
    }

    [Fact]
    public void GetSupplierReturnById_EmptyId_FailsOnSupplierReturnId()
    {
        var validator = new GetSupplierReturnByIdQueryValidator();

        var result = validator.Validate(new GetSupplierReturnByIdQuery(Guid.Empty));

        result.IsValid.Should().BeFalse();
        result.Errors.Select(e => e.PropertyName).Should().Contain("SupplierReturnId");
    }

    [Fact]
    public void ListSupplierReturns_Valid_Passes()
    {
        var validator = new ListSupplierReturnsQueryValidator();

        var result = validator.Validate(new ListSupplierReturnsQuery(new PaginationParams(1, 20), null, null));

        result.IsValid.Should().BeTrue();
        result.Errors.Should().BeEmpty();
    }

    [Fact]
    public void ListSupplierReturns_PageZero_FailsOnPage()
    {
        var validator = new ListSupplierReturnsQueryValidator();

        var result = validator.Validate(new ListSupplierReturnsQuery(new PaginationParams(0, 20), null, null));

        result.IsValid.Should().BeFalse();
        result.Errors.Select(e => e.PropertyName).Should().Contain("Paging.Page");
    }

    [Fact]
    public void GetThreeWayMatchById_Valid_Passes()
    {
        var validator = new GetThreeWayMatchByIdQueryValidator();

        var result = validator.Validate(new GetThreeWayMatchByIdQuery(Guid.NewGuid()));

        result.IsValid.Should().BeTrue();
        result.Errors.Should().BeEmpty();
    }

    [Fact]
    public void GetThreeWayMatchById_EmptyId_FailsOnThreeWayMatchId()
    {
        var validator = new GetThreeWayMatchByIdQueryValidator();

        var result = validator.Validate(new GetThreeWayMatchByIdQuery(Guid.Empty));

        result.IsValid.Should().BeFalse();
        result.Errors.Select(e => e.PropertyName).Should().Contain("ThreeWayMatchId");
    }

    [Fact]
    public void ListThreeWayMatches_Valid_Passes()
    {
        var validator = new ListThreeWayMatchesQueryValidator();

        var result = validator.Validate(new ListThreeWayMatchesQuery(new PaginationParams(1, 20), null, null, null));

        result.IsValid.Should().BeTrue();
        result.Errors.Should().BeEmpty();
    }

    [Fact]
    public void ListThreeWayMatches_PageSizeZero_FailsOnPageSize()
    {
        var validator = new ListThreeWayMatchesQueryValidator();

        var result = validator.Validate(new ListThreeWayMatchesQuery(new PaginationParams(1, 0), null, null, null));

        result.IsValid.Should().BeFalse();
        result.Errors.Select(e => e.PropertyName).Should().Contain("Paging.PageSize");
    }
}
