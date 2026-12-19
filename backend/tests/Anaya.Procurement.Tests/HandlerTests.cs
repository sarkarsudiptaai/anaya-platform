using System.Linq.Expressions;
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
using Anaya.Procurement.Application.Repositories;
using Anaya.Procurement.Domain;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentAssertions;
using Xunit;

namespace Anaya.Procurement.Tests;

/// <summary>
/// Handler tests against hand-written in-memory fake repositories. No Moq,
/// no database. The fakes implement the aggregate repository interfaces from
/// Anaya.Procurement.Application, so a handler only ever sees the interface
/// surface it would see in production. Pattern copied from
/// Anaya.Catalog.Tests.HandlerTests.
///
/// VERIFIED handler surface (read from Anaya.Procurement.Application on
/// 2026-12-04 — this file was aligned to the landed layer, not to a
/// pre-build assumption):
///   Commands wrap a *Request record (in Anaya.Procurement.Application),
///   one file per command/query holding the command, handler and validator:
///     CreateSupplierCommand(CreateSupplierRequest) : ICommand&lt;SupplierResponse&gt;
///       CreateSupplierRequest(Code, Name, Gstin, ContactJson, PaymentTerms)
///     UpdateSupplierCommand(SupplierId, UpdateSupplierRequest)
///     DeactivateSupplierCommand(SupplierId) / DeleteSupplierCommand(SupplierId) : ICommand
///     CreatePurchaseOrderCommand(CreatePurchaseOrderRequest)
///         : ICommand&lt;PurchaseOrderResponse&gt;
///       CreatePurchaseOrderRequest(PoNumber, SupplierId, StoreId, OrderDate,
///         ExpectedDate, IdempotencyKey, Lines)
///       CreatePurchaseOrderLineItem(SkuId, UomId, QtyOrdered, UnitCost)
///     UpdatePurchaseOrderCommand(PurchaseOrderId, UpdatePurchaseOrderRequest)
///       UpdatePurchaseOrderRequest(OrderDate, ExpectedDate, Lines)
///     ApprovePurchaseOrderCommand(PurchaseOrderId, ApprovedBy)
///     SubmitPurchaseOrderCommand / CancelPurchaseOrderCommand /
///       ClosePurchaseOrderCommand (PurchaseOrderId)
///     CreateGoodsReceiptCommand(CreateGoodsReceiptRequest)
///       CreateGoodsReceiptRequest(GrnNumber, PoId, StoreId, ReceivedDate,
///         IdempotencyKey, Lines)
///       CreateGoodsReceiptLineItem(PoLineId, SkuId, QtyReceived, QtyAccepted, BatchId)
///     UpdateGoodsReceiptCommand(GoodsReceiptId, CreateGoodsReceiptRequest)
///     SubmitGoodsReceiptForQcCommand / PostGoodsReceiptCommand /
///       RejectGoodsReceiptCommand (GoodsReceiptId)
///     RecordGoodsReceiptQcCommand(GoodsReceiptId, GoodsReceiptLineId, Passed)
///     CreateSupplierInvoiceCommand(CreateSupplierInvoiceRequest)
///       CreateSupplierInvoiceRequest(InvoiceNumber, SupplierId, PoId,
///         InvoiceDate, Amount, TaxAmount)
///     MatchSupplierInvoiceCommand(InvoiceId, MatchSupplierInvoiceRequest(GrnId))
///         : ICommand&lt;ThreeWayMatchResponse&gt;
///     ApproveSupplierInvoiceCommand / MarkSupplierInvoicePaidCommand (InvoiceId)
///     CreateSupplierReturnCommand(CreateSupplierReturnRequest)
///       CreateSupplierReturnRequest(GrnId, SkuId, Qty, ReasonCode)
///     ApproveSupplierReturnCommand / CompleteSupplierReturnCommand (SupplierReturnId)
///     ResolveThreeWayMismatchCommand(ThreeWayMatchId, ResolvedBy)
///   Queries (List + GetById per aggregate):
///     ListSuppliersQuery(Paging, Search, Status) / GetSupplierByIdQuery(SupplierId)
///     ListPurchaseOrdersQuery(Paging, SupplierId, StoreId, Status, Search)
///     GetPurchaseOrderByIdQuery(PurchaseOrderId)
///     ListGoodsReceiptsQuery(Paging, PurchaseOrderId, StoreId, Status, Search)
///     GetGoodsReceiptByIdQuery(GoodsReceiptId)
///     ListSupplierInvoicesQuery(Paging, SupplierId, PurchaseOrderId, Status, Search)
///     GetSupplierInvoiceByIdQuery(InvoiceId)
///     ListSupplierReturnsQuery(Paging, GoodsReceiptId, Status)
///     GetSupplierReturnByIdQuery(SupplierReturnId)
///     ListThreeWayMatchesQuery(Paging, PurchaseOrderId, InvoiceId, Status)
///     GetThreeWayMatchByIdQuery(ThreeWayMatchId)
///   Handler constructors (verified against the landed code):
///     CreatePurchaseOrderCommandHandler(IPurchaseOrderRepository,
///         IPurchaseOrderLineRepository, ISupplierRepository, IUnitOfWork,
///         IOutboxWriter, ITenantProvider)
///     ApprovePurchaseOrderCommandHandler(IPurchaseOrderRepository,
///         IPurchaseOrderLineRepository, IUnitOfWork, IOutboxWriter, ITenantProvider)
///     Submit/Cancel/Close/UpdatePurchaseOrderCommandHandler
///         (IPurchaseOrderRepository, IPurchaseOrderLineRepository, IUnitOfWork)
///     CreateGoodsReceiptCommandHandler(IGoodsReceiptRepository,
///         IGoodsReceiptLineRepository, IPurchaseOrderRepository,
///         IPurchaseOrderLineRepository, IUnitOfWork)
///     PostGoodsReceiptCommandHandler(IGoodsReceiptRepository,
///         IGoodsReceiptLineRepository, IPurchaseOrderRepository,
///         IPurchaseOrderLineRepository, IUnitOfWork, IOutboxWriter, ITenantProvider)
///     SubmitForQc/Reject/RecordQc GoodsReceipt handlers
///         (IGoodsReceiptRepository, IGoodsReceiptLineRepository, IUnitOfWork)
///     UpdateGoodsReceiptCommandHandler(IGoodsReceiptRepository,
///         IGoodsReceiptLineRepository, IPurchaseOrderLineRepository, IUnitOfWork)
///     CreateSupplierInvoiceCommandHandler(ISupplierInvoiceRepository,
///         ISupplierRepository, IPurchaseOrderRepository, IUnitOfWork)
///     MatchSupplierInvoiceCommandHandler(ISupplierInvoiceRepository,
///         IGoodsReceiptRepository, IGoodsReceiptLineRepository,
///         IPurchaseOrderLineRepository, IThreeWayMatchRepository,
///         IUnitOfWork, IOutboxWriter, ITenantProvider)
///     ApproveSupplierInvoiceCommandHandler(ISupplierInvoiceRepository,
///         IThreeWayMatchRepository, IUnitOfWork, IOutboxWriter, ITenantProvider)
///     MarkSupplierInvoicePaidCommandHandler(ISupplierInvoiceRepository, IUnitOfWork)
///     CreateSupplierReturnCommandHandler(ISupplierReturnRepository,
///         IGoodsReceiptRepository, IGoodsReceiptLineRepository, IUnitOfWork)
///     ApproveSupplierReturnCommandHandler(ISupplierReturnRepository, IUnitOfWork)
///     CompleteSupplierReturnCommandHandler(ISupplierReturnRepository,
///         IUnitOfWork, IOutboxWriter, ITenantProvider)
///     Create/Update/DeactivateSupplierCommandHandler(ISupplierRepository, IUnitOfWork)
///     DeleteSupplierCommandHandler(ISupplierRepository, IPurchaseOrderRepository, IUnitOfWork)
///     ResolveThreeWayMismatchCommandHandler(IThreeWayMatchRepository, IUnitOfWork)
///     GetById query handlers take their aggregate repository (+ the line
///       repository for PurchaseOrder and GoodsReceipt, which populate Lines)
///     List query handlers take their single aggregate repository.
///   Outbox (verified): only these handlers write events — Create PO
///   (ProcurementPurchaseOrderCreated), Approve PO
///   (ProcurementPurchaseOrderApproved), Post GRN (ProcurementGoodsReceived),
///   Match invoice (ProcurementInvoiceMatched / ProcurementInvoiceMismatch),
///   Approve invoice (ProcurementInvoiceApproved), Complete return
///   (ProcurementSupplierReturnCompleted). Every other create/update stays
///   silent. The Guid.Empty regression is proven here by asserting the
///   handler forwards the entity's real id into the outbox payload.
///   NOT testable with in-memory fakes, so deliberately absent here: the
///   duplicate PO number / GRN number / invoice number → Conflict that
///   relies on the database unique constraint (DbUpdateException). The
///   ExistsAsync pre-check covers the same outcome in these tests; the
///   race fallback is covered by the database-gated Api tests instead.
/// </summary>
public sealed class HandlerTests
{
    private static readonly DateOnly Today = new(2026, 12, 4);

    // -- Supplier commands -------------------------------------------------

    [Fact]
    public async Task CreateSupplier_WithValidInput_SucceedsAndWritesNothingToOutbox()
    {
        var world = new World();

        var result = await world.CreateSupplierHandler().Handle(new CreateSupplierCommand(
            new CreateSupplierRequest("SUP-1", "Anaya Wholesale", null, null, "NET 30")),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Code.Should().Be("SUP-1");
        result.Value!.Id.Should().NotBe(Guid.Empty);
        result.Value!.Status.Should().Be(Supplier.Active);
        world.Db.Suppliers.Should().HaveCount(1);
        world.Outbox.Written.Should().BeEmpty();
        world.Uow.SaveChangesCalls.Should().Be(1);
    }

    [Fact]
    public async Task CreateSupplier_WithDuplicateCode_ReturnsConflictAndWritesNothing()
    {
        var world = new World();
        var handler = world.CreateSupplierHandler();
        var first = await handler.Handle(new CreateSupplierCommand(
            new CreateSupplierRequest("SUP-1", "First", null, null, null)), CancellationToken.None);
        first.IsSuccess.Should().BeTrue();

        var second = await handler.Handle(new CreateSupplierCommand(
            new CreateSupplierRequest("SUP-1", "Second", null, null, null)), CancellationToken.None);

        second.IsFailure.Should().BeTrue();
        second.Error!.Code.Should().Be("conflict");
        world.Db.Suppliers.Should().HaveCount(1);
        world.Uow.SaveChangesCalls.Should().Be(1);
    }

    [Fact]
    public async Task CreateSupplier_WithBlankCode_ReturnsValidation()
    {
        var world = new World();

        var result = await world.CreateSupplierHandler().Handle(new CreateSupplierCommand(
            new CreateSupplierRequest("  ", "Anaya Wholesale", null, null, null)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        world.Db.Suppliers.Should().BeEmpty();
        world.Uow.SaveChangesCalls.Should().Be(0);
    }

    [Fact]
    public async Task UpdateSupplier_WithValidInput_Succeeds()
    {
        var world = new World();
        var supplier = world.SeedSupplier();

        var result = await world.UpdateSupplierHandler().Handle(new UpdateSupplierCommand(
            supplier.Id, new UpdateSupplierRequest("Anaya Wholesale Ltd", "29ABCDE1234F1Z5", null, "NET 15")),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Name.Should().Be("Anaya Wholesale Ltd");
        result.Value!.Gstin.Should().Be("29ABCDE1234F1Z5");
        result.Value!.Code.Should().Be(supplier.Code);
        world.Uow.SaveChangesCalls.Should().Be(1);
    }

    [Fact]
    public async Task UpdateSupplier_WithUnknownId_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.UpdateSupplierHandler().Handle(new UpdateSupplierCommand(
            Guid.NewGuid(), new UpdateSupplierRequest("No one", null, null, null)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task DeactivateSupplier_SucceedsAndSetsInactive()
    {
        var world = new World();
        var supplier = world.SeedSupplier();

        var result = await world.DeactivateSupplierHandler().Handle(
            new DeactivateSupplierCommand(supplier.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(Supplier.Inactive);
        world.Db.Suppliers.Single().Status.Should().Be(Supplier.Inactive);
    }

    [Fact]
    public async Task DeactivateSupplier_WithUnknownId_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.DeactivateSupplierHandler().Handle(
            new DeactivateSupplierCommand(Guid.NewGuid()), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task DeleteSupplier_WhenUnused_SucceedsAndRemovesRow()
    {
        var world = new World();
        var supplier = world.SeedSupplier();

        var result = await world.DeleteSupplierHandler().Handle(
            new DeleteSupplierCommand(supplier.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        world.Db.Suppliers.Should().BeEmpty();
        world.Uow.SaveChangesCalls.Should().Be(1);
    }

    [Fact]
    public async Task DeleteSupplier_WithPurchaseOrders_ReturnsConflict()
    {
        var world = new World();
        var supplier = world.SeedSupplier();
        world.SeedPurchaseOrder(supplier);

        var result = await world.DeleteSupplierHandler().Handle(
            new DeleteSupplierCommand(supplier.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("conflict");
        world.Db.Suppliers.Should().HaveCount(1);
    }

    [Fact]
    public async Task DeleteSupplier_WithUnknownId_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.DeleteSupplierHandler().Handle(
            new DeleteSupplierCommand(Guid.NewGuid()), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    // -- PurchaseOrder commands --------------------------------------------

    [Fact]
    public async Task CreatePurchaseOrder_WithValidInput_SucceedsWithTotalAndCreatedOutboxRow()
    {
        var world = new World();
        var supplier = world.SeedSupplier();
        var skuId = Guid.NewGuid();

        var result = await world.CreatePurchaseOrderHandler().Handle(new CreatePurchaseOrderCommand(
            new CreatePurchaseOrderRequest("PO-2001", supplier.Id, Guid.NewGuid(), Today, null, null,
                new[] { new CreatePurchaseOrderLineItem(skuId, null, 8m, 99m) })),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.PoNumber.Should().Be("PO-2001");
        result.Value!.Id.Should().NotBe(Guid.Empty);
        result.Value!.Status.Should().Be(PurchaseOrder.Draft);
        result.Value!.TotalAmount.Should().Be(8m * 99m);
        result.Value!.Lines.Should().HaveCount(1);
        result.Value!.Lines[0].QtyOrdered.Should().Be(8m);
        world.Db.PurchaseOrders.Should().HaveCount(1);
        world.Db.PurchaseOrderLines.Should().HaveCount(1);
        world.Outbox.Written.Should().ContainSingle(w =>
            w.EventType == "ProcurementPurchaseOrderCreated" && w.AggregateId == result.Value!.Id);
        world.Outbox.Written.Single().Payload.Should().BeOfType<ProcurementPurchaseOrderCreated>();
        var payload = (ProcurementPurchaseOrderCreated)world.Outbox.Written.Single().Payload;
        payload.PoNumber.Should().Be("PO-2001");
        payload.SupplierId.Should().Be(supplier.Id);
        payload.TotalAmount.Should().Be(8m * 99m);
        world.Uow.SaveChangesCalls.Should().Be(1);
    }

    [Fact]
    public async Task CreatePurchaseOrder_WithDuplicatePoNumber_ReturnsConflict()
    {
        var world = new World();
        var supplier = world.SeedSupplier();
        var handler = world.CreatePurchaseOrderHandler();
        var request = new CreatePurchaseOrderRequest("PO-2001", supplier.Id, Guid.NewGuid(), Today, null, null,
            new[] { new CreatePurchaseOrderLineItem(Guid.NewGuid(), null, 1m, 10m) });
        var first = await handler.Handle(new CreatePurchaseOrderCommand(request), CancellationToken.None);
        first.IsSuccess.Should().BeTrue();

        var second = await handler.Handle(new CreatePurchaseOrderCommand(request), CancellationToken.None);

        second.IsFailure.Should().BeTrue();
        second.Error!.Code.Should().Be("conflict");
        world.Db.PurchaseOrders.Should().HaveCount(1);
        world.Outbox.Written.Should().HaveCount(1);
    }

    [Fact]
    public async Task CreatePurchaseOrder_WithUnknownSupplier_ReturnsValidation()
    {
        var world = new World();

        var result = await world.CreatePurchaseOrderHandler().Handle(new CreatePurchaseOrderCommand(
            new CreatePurchaseOrderRequest("PO-2001", Guid.NewGuid(), Guid.NewGuid(), Today, null, null,
                new[] { new CreatePurchaseOrderLineItem(Guid.NewGuid(), null, 1m, 10m) })),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        result.Error!.Message.Should().Contain("Supplier does not exist");
        world.Db.PurchaseOrders.Should().BeEmpty();
        world.Outbox.Written.Should().BeEmpty();
        world.Uow.SaveChangesCalls.Should().Be(0);
    }

    [Fact]
    public async Task CreatePurchaseOrder_WithSameIdempotencyKey_ReturnsOriginalWithoutSecondRow()
    {
        var world = new World();
        var supplier = world.SeedSupplier();
        var handler = world.CreatePurchaseOrderHandler();
        var request = new CreatePurchaseOrderRequest("PO-2001", supplier.Id, Guid.NewGuid(), Today, null, "key-1",
            new[] { new CreatePurchaseOrderLineItem(Guid.NewGuid(), null, 1m, 10m) });
        var first = await handler.Handle(new CreatePurchaseOrderCommand(request), CancellationToken.None);
        first.IsSuccess.Should().BeTrue();

        var second = await handler.Handle(new CreatePurchaseOrderCommand(request), CancellationToken.None);

        second.IsSuccess.Should().BeTrue();
        second.Value!.Id.Should().Be(first.Value!.Id);
        second.Value!.PoNumber.Should().Be("PO-2001");
        world.Db.PurchaseOrders.Should().HaveCount(1);
        world.Outbox.Written.Should().HaveCount(1);
        world.Uow.SaveChangesCalls.Should().Be(1);
    }

    [Fact]
    public async Task ApprovePurchaseOrder_WhenDraft_RecordsApproverStaysDraftAndWritesOutboxRow()
    {
        var world = new World();
        var supplier = world.SeedSupplier();
        var (order, _) = world.SeedPurchaseOrder(supplier);
        var approver = Guid.NewGuid();

        var result = await world.ApprovePurchaseOrderHandler().Handle(
            new ApprovePurchaseOrderCommand(order.Id, approver), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.ApprovedBy.Should().Be(approver);
        result.Value!.Status.Should().Be(PurchaseOrder.Draft);
        world.Outbox.Written.Should().ContainSingle(w =>
            w.EventType == "ProcurementPurchaseOrderApproved" && w.AggregateId == order.Id);
        var payload = (ProcurementPurchaseOrderApproved)world.Outbox.Written.Single().Payload;
        payload.ApprovedBy.Should().Be(approver);
        payload.PoNumber.Should().Be(order.PoNumber);
        world.Uow.SaveChangesCalls.Should().Be(1);
    }

    [Fact]
    public async Task ApprovePurchaseOrder_WhenSent_ReturnsValidation()
    {
        var world = new World();
        var supplier = world.SeedSupplier();
        var (order, _) = world.SeedSentOrder(supplier);

        var result = await world.ApprovePurchaseOrderHandler().Handle(
            new ApprovePurchaseOrderCommand(order.Id, Guid.NewGuid()), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task ApprovePurchaseOrder_WithUnknownId_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.ApprovePurchaseOrderHandler().Handle(
            new ApprovePurchaseOrderCommand(Guid.NewGuid(), Guid.NewGuid()), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task SubmitPurchaseOrder_AfterApproval_MovesToSent()
    {
        var world = new World();
        var supplier = world.SeedSupplier();
        var (order, _) = world.SeedPurchaseOrder(supplier);
        await world.ApprovePurchaseOrderHandler().Handle(
            new ApprovePurchaseOrderCommand(order.Id, Guid.NewGuid()), CancellationToken.None);

        var result = await world.SubmitPurchaseOrderHandler().Handle(
            new SubmitPurchaseOrderCommand(order.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(PurchaseOrder.Sent);
        world.Outbox.Written.Should().HaveCount(1);
    }

    [Fact]
    public async Task SubmitPurchaseOrder_WithoutApproval_ReturnsValidation()
    {
        var world = new World();
        var supplier = world.SeedSupplier();
        var (order, _) = world.SeedPurchaseOrder(supplier);

        var result = await world.SubmitPurchaseOrderHandler().Handle(
            new SubmitPurchaseOrderCommand(order.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        result.Error!.Message.Should().Contain("must be approved");
    }

    [Fact]
    public async Task SubmitPurchaseOrder_WithUnknownId_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.SubmitPurchaseOrderHandler().Handle(
            new SubmitPurchaseOrderCommand(Guid.NewGuid()), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task CancelPurchaseOrder_FromDraft_Succeeds()
    {
        var world = new World();
        var supplier = world.SeedSupplier();
        var (order, _) = world.SeedPurchaseOrder(supplier);

        var result = await world.CancelPurchaseOrderHandler().Handle(
            new CancelPurchaseOrderCommand(order.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(PurchaseOrder.Cancelled);
    }

    [Fact]
    public async Task CancelPurchaseOrder_FromSent_Succeeds()
    {
        var world = new World();
        var supplier = world.SeedSupplier();
        var (order, _) = world.SeedSentOrder(supplier);

        var result = await world.CancelPurchaseOrderHandler().Handle(
            new CancelPurchaseOrderCommand(order.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(PurchaseOrder.Cancelled);
    }

    [Fact]
    public async Task CancelPurchaseOrder_FromReceived_ReturnsValidation()
    {
        var world = new World();
        var supplier = world.SeedSupplier();
        var (order, lines) = world.SeedSentOrder(supplier);
        await world.PostGrnAsync(order, lines, 10m);

        var result = await world.CancelPurchaseOrderHandler().Handle(
            new CancelPurchaseOrderCommand(order.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        order.Status.Should().Be(PurchaseOrder.Received);
    }

    [Fact]
    public async Task CancelPurchaseOrder_WithUnknownId_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.CancelPurchaseOrderHandler().Handle(
            new CancelPurchaseOrderCommand(Guid.NewGuid()), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task ClosePurchaseOrder_FromReceived_Succeeds()
    {
        var world = new World();
        var supplier = world.SeedSupplier();
        var (order, lines) = world.SeedSentOrder(supplier);
        await world.PostGrnAsync(order, lines, 10m);

        var result = await world.ClosePurchaseOrderHandler().Handle(
            new ClosePurchaseOrderCommand(order.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(PurchaseOrder.Closed);
    }

    [Fact]
    public async Task ClosePurchaseOrder_FromDraft_ReturnsValidation()
    {
        var world = new World();
        var supplier = world.SeedSupplier();
        var (order, _) = world.SeedPurchaseOrder(supplier);

        var result = await world.ClosePurchaseOrderHandler().Handle(
            new ClosePurchaseOrderCommand(order.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task UpdatePurchaseOrder_WhenDraft_ReplacesLinesAndRecomputesTotal()
    {
        var world = new World();
        var supplier = world.SeedSupplier();
        var (order, _) = world.SeedPurchaseOrder(supplier);
        var newSku = Guid.NewGuid();

        var result = await world.UpdatePurchaseOrderHandler().Handle(new UpdatePurchaseOrderCommand(
            order.Id, new UpdatePurchaseOrderRequest(Today, Today.AddDays(7),
                new[] { new CreatePurchaseOrderLineItem(newSku, null, 5m, 165m) })),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.TotalAmount.Should().Be(5m * 165m);
        result.Value!.Lines.Should().HaveCount(1);
        result.Value!.Lines[0].SkuId.Should().Be(newSku);
        world.Db.PurchaseOrderLines.Should().HaveCount(1);
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task UpdatePurchaseOrder_WhenSent_ReturnsValidation()
    {
        var world = new World();
        var supplier = world.SeedSupplier();
        var (order, _) = world.SeedSentOrder(supplier);

        var result = await world.UpdatePurchaseOrderHandler().Handle(new UpdatePurchaseOrderCommand(
            order.Id, new UpdatePurchaseOrderRequest(Today, null,
                new[] { new CreatePurchaseOrderLineItem(Guid.NewGuid(), null, 1m, 10m) })),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task UpdatePurchaseOrder_WithUnknownId_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.UpdatePurchaseOrderHandler().Handle(new UpdatePurchaseOrderCommand(
            Guid.NewGuid(), new UpdatePurchaseOrderRequest(Today, null,
                new[] { new CreatePurchaseOrderLineItem(Guid.NewGuid(), null, 1m, 10m) })),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    // -- GoodsReceipt commands ---------------------------------------------

    [Fact]
    public async Task CreateGoodsReceipt_WithValidInput_SucceedsAsDraftWithNoOutboxRow()
    {
        var world = new World();
        var supplier = world.SeedSupplier();
        var (order, lines) = world.SeedSentOrder(supplier);
        var poLine = lines[0];

        var result = await world.CreateGoodsReceiptHandler().Handle(new CreateGoodsReceiptCommand(
            new CreateGoodsReceiptRequest("GRN-1001", order.Id, Guid.NewGuid(), Today, null,
                new[] { new CreateGoodsReceiptLineItem(poLine.Id, poLine.SkuId, 8m, 8m, null) })),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.GrnNumber.Should().Be("GRN-1001");
        result.Value!.Id.Should().NotBe(Guid.Empty);
        result.Value!.Status.Should().Be(GoodsReceipt.Draft);
        result.Value!.Lines.Should().HaveCount(1);
        result.Value!.Lines[0].QtyReceived.Should().Be(8m);
        result.Value!.Lines[0].QtyRejected.Should().Be(0m);
        world.Db.GoodsReceipts.Should().HaveCount(1);
        world.Db.GoodsReceiptLines.Should().HaveCount(1);
        world.Outbox.Written.Should().BeEmpty();
        world.Uow.SaveChangesCalls.Should().Be(1);
    }

    [Fact]
    public async Task CreateGoodsReceipt_AgainstDraftOrder_ReturnsValidation()
    {
        var world = new World();
        var supplier = world.SeedSupplier();
        var (order, lines) = world.SeedPurchaseOrder(supplier);
        var poLine = lines[0];

        var result = await world.CreateGoodsReceiptHandler().Handle(new CreateGoodsReceiptCommand(
            new CreateGoodsReceiptRequest("GRN-1001", order.Id, Guid.NewGuid(), Today, null,
                new[] { new CreateGoodsReceiptLineItem(poLine.Id, poLine.SkuId, 8m, 8m, null) })),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        result.Error!.Message.Should().Contain("DRAFT");
        world.Db.GoodsReceipts.Should().BeEmpty();
    }

    [Fact]
    public async Task CreateGoodsReceipt_WithUnknownPurchaseOrder_ReturnsValidation()
    {
        var world = new World();

        var result = await world.CreateGoodsReceiptHandler().Handle(new CreateGoodsReceiptCommand(
            new CreateGoodsReceiptRequest("GRN-1001", Guid.NewGuid(), Guid.NewGuid(), Today, null,
                new[] { new CreateGoodsReceiptLineItem(Guid.NewGuid(), Guid.NewGuid(), 8m, 8m, null) })),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        result.Error!.Message.Should().Contain("Purchase order does not exist");
    }

    [Fact]
    public async Task CreateGoodsReceipt_WithDuplicateGrnNumber_ReturnsConflict()
    {
        var world = new World();
        var supplier = world.SeedSupplier();
        var (order, lines) = world.SeedSentOrder(supplier);
        var poLine = lines[0];
        var handler = world.CreateGoodsReceiptHandler();
        var request = new CreateGoodsReceiptRequest("GRN-1001", order.Id, Guid.NewGuid(), Today, null,
            new[] { new CreateGoodsReceiptLineItem(poLine.Id, poLine.SkuId, 8m, 8m, null) });
        var first = await handler.Handle(new CreateGoodsReceiptCommand(request), CancellationToken.None);
        first.IsSuccess.Should().BeTrue();

        var second = await handler.Handle(new CreateGoodsReceiptCommand(request), CancellationToken.None);

        second.IsFailure.Should().BeTrue();
        second.Error!.Code.Should().Be("conflict");
        world.Db.GoodsReceipts.Should().HaveCount(1);
    }

    [Fact]
    public async Task CreateGoodsReceipt_WithLineFromAnotherOrder_ReturnsValidation()
    {
        var world = new World();
        var supplier = world.SeedSupplier();
        var (order, _) = world.SeedSentOrder(supplier);
        var (_, otherLines) = world.SeedSentOrder(supplier, "PO-2002");
        var foreignLine = otherLines[0];

        var result = await world.CreateGoodsReceiptHandler().Handle(new CreateGoodsReceiptCommand(
            new CreateGoodsReceiptRequest("GRN-1001", order.Id, Guid.NewGuid(), Today, null,
                new[] { new CreateGoodsReceiptLineItem(foreignLine.Id, foreignLine.SkuId, 8m, 8m, null) })),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        result.Error!.Message.Should().Contain("does not belong to this purchase order");
    }

    [Fact]
    public async Task CreateGoodsReceipt_WithSkuMismatch_ReturnsValidation()
    {
        var world = new World();
        var supplier = world.SeedSupplier();
        var (order, lines) = world.SeedSentOrder(supplier);
        var poLine = lines[0];

        var result = await world.CreateGoodsReceiptHandler().Handle(new CreateGoodsReceiptCommand(
            new CreateGoodsReceiptRequest("GRN-1001", order.Id, Guid.NewGuid(), Today, null,
                new[] { new CreateGoodsReceiptLineItem(poLine.Id, Guid.NewGuid(), 8m, 8m, null) })),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        result.Error!.Message.Should().Contain("SKU does not match");
    }

    [Fact]
    public async Task CreateGoodsReceipt_WithSameIdempotencyKey_ReturnsOriginalWithoutSecondRow()
    {
        var world = new World();
        var supplier = world.SeedSupplier();
        var (order, lines) = world.SeedSentOrder(supplier);
        var poLine = lines[0];
        var handler = world.CreateGoodsReceiptHandler();
        var request = new CreateGoodsReceiptRequest("GRN-1001", order.Id, Guid.NewGuid(), Today, "grn-key-1",
            new[] { new CreateGoodsReceiptLineItem(poLine.Id, poLine.SkuId, 8m, 8m, null) });
        var first = await handler.Handle(new CreateGoodsReceiptCommand(request), CancellationToken.None);
        first.IsSuccess.Should().BeTrue();

        var second = await handler.Handle(new CreateGoodsReceiptCommand(request), CancellationToken.None);

        second.IsSuccess.Should().BeTrue();
        second.Value!.Id.Should().Be(first.Value!.Id);
        world.Db.GoodsReceipts.Should().HaveCount(1);
        world.Uow.SaveChangesCalls.Should().Be(1);
    }

    [Fact]
    public async Task SubmitGoodsReceiptForQc_FromDraft_MovesToQcPending()
    {
        var world = new World();
        var supplier = world.SeedSupplier();
        var (order, lines) = world.SeedSentOrder(supplier);
        var receipt = world.SeedGoodsReceipt(order, lines, 8m, 8m);

        var result = await world.SubmitGoodsReceiptForQcHandler().Handle(
            new SubmitGoodsReceiptForQcCommand(receipt.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(GoodsReceipt.QcPending);
    }

    [Fact]
    public async Task SubmitGoodsReceiptForQc_WhenAlreadyQcPending_ReturnsValidation()
    {
        var world = new World();
        var supplier = world.SeedSupplier();
        var (order, lines) = world.SeedSentOrder(supplier);
        var receipt = world.SeedGoodsReceipt(order, lines, 8m, 8m);
        receipt.SubmitForQc();

        var result = await world.SubmitGoodsReceiptForQcHandler().Handle(
            new SubmitGoodsReceiptForQcCommand(receipt.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task RecordGoodsReceiptQc_Pass_KeepsAcceptedQuantities()
    {
        var world = new World();
        var supplier = world.SeedSupplier();
        var (order, lines) = world.SeedSentOrder(supplier);
        var receipt = world.SeedGoodsReceipt(order, lines, 10m, 8m);
        receipt.SubmitForQc();
        var receiptLine = world.Db.GoodsReceiptLines.Single();

        var result = await world.RecordGoodsReceiptQcHandler().Handle(
            new RecordGoodsReceiptQcCommand(receipt.Id, receiptLine.Id, true), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.QcStatus.Should().Be(GoodsReceiptLine.QcPass);
        result.Value!.QtyAccepted.Should().Be(8m);
        result.Value!.QtyRejected.Should().Be(2m);
    }

    [Fact]
    public async Task RecordGoodsReceiptQc_Fail_RejectsWholeLine()
    {
        var world = new World();
        var supplier = world.SeedSupplier();
        var (order, lines) = world.SeedSentOrder(supplier);
        var receipt = world.SeedGoodsReceipt(order, lines, 10m, 8m);
        receipt.SubmitForQc();
        var receiptLine = world.Db.GoodsReceiptLines.Single();

        var result = await world.RecordGoodsReceiptQcHandler().Handle(
            new RecordGoodsReceiptQcCommand(receipt.Id, receiptLine.Id, false), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.QcStatus.Should().Be(GoodsReceiptLine.QcFail);
        result.Value!.QtyAccepted.Should().Be(0m);
        result.Value!.QtyRejected.Should().Be(10m);
    }

    [Fact]
    public async Task RecordGoodsReceiptQc_Twice_ReturnsValidation()
    {
        var world = new World();
        var supplier = world.SeedSupplier();
        var (order, lines) = world.SeedSentOrder(supplier);
        var receipt = world.SeedGoodsReceipt(order, lines, 8m, 8m);
        receipt.SubmitForQc();
        var receiptLine = world.Db.GoodsReceiptLines.Single();
        await world.RecordGoodsReceiptQcHandler().Handle(
            new RecordGoodsReceiptQcCommand(receipt.Id, receiptLine.Id, true), CancellationToken.None);

        var result = await world.RecordGoodsReceiptQcHandler().Handle(
            new RecordGoodsReceiptQcCommand(receipt.Id, receiptLine.Id, true), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task RecordGoodsReceiptQc_WhenDraft_ReturnsValidation()
    {
        var world = new World();
        var supplier = world.SeedSupplier();
        var (order, lines) = world.SeedSentOrder(supplier);
        var receipt = world.SeedGoodsReceipt(order, lines, 8m, 8m);
        var receiptLine = world.Db.GoodsReceiptLines.Single();

        var result = await world.RecordGoodsReceiptQcHandler().Handle(
            new RecordGoodsReceiptQcCommand(receipt.Id, receiptLine.Id, true), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        result.Error!.Message.Should().Contain("QC_PENDING");
    }

    [Fact]
    public async Task RecordGoodsReceiptQc_WithLineFromAnotherReceipt_ReturnsNotFound()
    {
        var world = new World();
        var supplier = world.SeedSupplier();
        var (order, lines) = world.SeedSentOrder(supplier);
        var receipt = world.SeedGoodsReceipt(order, lines, 8m, 8m);
        receipt.SubmitForQc();
        var otherReceipt = world.SeedGoodsReceipt(order, lines, 8m, 8m, "GRN-1002");
        var foreignLine = world.Db.GoodsReceiptLines.Single(l => l.GrnId == otherReceipt.Id);

        var result = await world.RecordGoodsReceiptQcHandler().Handle(
            new RecordGoodsReceiptQcCommand(receipt.Id, foreignLine.Id, true), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task PostGoodsReceipt_FullReceipt_MovesOrderToReceivedAndWritesOutboxRow()
    {
        var world = new World();
        var supplier = world.SeedSupplier();
        var (order, lines) = world.SeedSentOrder(supplier);
        var receipt = world.SeedGoodsReceipt(order, lines, 10m, 10m);
        receipt.SubmitForQc();
        var receiptLine = world.Db.GoodsReceiptLines.Single();
        await world.RecordGoodsReceiptQcHandler().Handle(
            new RecordGoodsReceiptQcCommand(receipt.Id, receiptLine.Id, true), CancellationToken.None);

        var result = await world.PostGoodsReceiptHandler().Handle(
            new PostGoodsReceiptCommand(receipt.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(GoodsReceipt.Posted);
        lines[0].QtyReceived.Should().Be(10m);
        order.Status.Should().Be(PurchaseOrder.Received);
        world.Outbox.Written.Should().ContainSingle(w =>
            w.EventType == "ProcurementGoodsReceived" && w.AggregateId == receipt.Id);
        var payload = (ProcurementGoodsReceived)world.Outbox.Written.Single().Payload;
        payload.GrnNumber.Should().Be(receipt.GrnNumber);
        payload.Lines.Should().HaveCount(1);
        payload.Lines[0].QtyAccepted.Should().Be(10m);
        payload.Lines[0].SkuId.Should().Be(lines[0].SkuId);
    }

    [Fact]
    public async Task PostGoodsReceipt_PartialReceipt_MovesOrderToPartiallyReceived()
    {
        var world = new World();
        var supplier = world.SeedSupplier();
        var (order, lines) = world.SeedSentOrder(supplier);
        var receipt = world.SeedGoodsReceipt(order, lines, 8m, 8m);
        receipt.SubmitForQc();
        var receiptLine = world.Db.GoodsReceiptLines.Single();
        await world.RecordGoodsReceiptQcHandler().Handle(
            new RecordGoodsReceiptQcCommand(receipt.Id, receiptLine.Id, true), CancellationToken.None);

        var result = await world.PostGoodsReceiptHandler().Handle(
            new PostGoodsReceiptCommand(receipt.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        order.Status.Should().Be(PurchaseOrder.PartiallyReceived);
        lines[0].QtyReceived.Should().Be(8m);
    }

    [Fact]
    public async Task PostGoodsReceipt_WithUndecidedLine_ReturnsValidation()
    {
        var world = new World();
        var supplier = world.SeedSupplier();
        var (order, lines) = world.SeedSentOrder(supplier);
        var receipt = world.SeedGoodsReceipt(order, lines, 8m, 8m);
        receipt.SubmitForQc();

        var result = await world.PostGoodsReceiptHandler().Handle(
            new PostGoodsReceiptCommand(receipt.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        result.Error!.Message.Should().Contain("QC decision");
        receipt.Status.Should().Be(GoodsReceipt.QcPending);
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task PostGoodsReceipt_FromDraft_ReturnsValidation()
    {
        var world = new World();
        var supplier = world.SeedSupplier();
        var (order, lines) = world.SeedSentOrder(supplier);
        var receipt = world.SeedGoodsReceipt(order, lines, 8m, 8m);

        var result = await world.PostGoodsReceiptHandler().Handle(
            new PostGoodsReceiptCommand(receipt.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        result.Error!.Message.Should().Contain("QC_PENDING");
    }

    [Fact]
    public async Task PostGoodsReceipt_OverOrderedQuantity_ReturnsValidationAndSavesNothing()
    {
        var world = new World();
        var supplier = world.SeedSupplier();
        var (order, lines) = world.SeedSentOrder(supplier);
        await world.PostGrnAsync(order, lines, 8m);
        var second = world.SeedGoodsReceipt(order, lines, 5m, 5m, "GRN-1002");
        second.SubmitForQc();
        var secondLine = world.Db.GoodsReceiptLines.Single(l => l.GrnId == second.Id);
        await world.RecordGoodsReceiptQcHandler().Handle(
            new RecordGoodsReceiptQcCommand(second.Id, secondLine.Id, true), CancellationToken.None);
        var savesBefore = world.Uow.SaveChangesCalls;

        var result = await world.PostGoodsReceiptHandler().Handle(
            new PostGoodsReceiptCommand(second.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        result.Error!.Message.Should().Contain("Cannot receive");
        lines[0].QtyReceived.Should().Be(8m);
        second.Status.Should().Be(GoodsReceipt.QcPending);
        world.Uow.SaveChangesCalls.Should().Be(savesBefore);
        world.Outbox.Written.Should().HaveCount(1);
    }

    [Fact]
    public async Task PostGoodsReceipt_WithUnknownId_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.PostGoodsReceiptHandler().Handle(
            new PostGoodsReceiptCommand(Guid.NewGuid()), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task RejectGoodsReceipt_FromDraft_Succeeds()
    {
        var world = new World();
        var supplier = world.SeedSupplier();
        var (order, lines) = world.SeedSentOrder(supplier);
        var receipt = world.SeedGoodsReceipt(order, lines, 8m, 8m);

        var result = await world.RejectGoodsReceiptHandler().Handle(
            new RejectGoodsReceiptCommand(receipt.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(GoodsReceipt.Rejected);
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task RejectGoodsReceipt_FromPosted_ReturnsValidation()
    {
        var world = new World();
        var supplier = world.SeedSupplier();
        var (order, lines) = world.SeedSentOrder(supplier);
        var receipt = await world.PostGrnAsync(order, lines, 10m);

        var result = await world.RejectGoodsReceiptHandler().Handle(
            new RejectGoodsReceiptCommand(receipt.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task UpdateGoodsReceipt_WhenDraft_ReplacesLines()
    {
        var world = new World();
        var supplier = world.SeedSupplier();
        var (order, lines) = world.SeedSentOrder(supplier);
        var receipt = world.SeedGoodsReceipt(order, lines, 8m, 8m);
        var poLine = lines[0];

        var result = await world.UpdateGoodsReceiptHandler().Handle(new UpdateGoodsReceiptCommand(
            receipt.Id, new CreateGoodsReceiptRequest("GRN-1001", order.Id, Guid.NewGuid(), Today, null,
                new[] { new CreateGoodsReceiptLineItem(poLine.Id, poLine.SkuId, 5m, 4m, null) })),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Lines.Should().HaveCount(1);
        result.Value!.Lines[0].QtyReceived.Should().Be(5m);
        result.Value!.Lines[0].QtyAccepted.Should().Be(4m);
        result.Value!.Lines[0].QtyRejected.Should().Be(1m);
        world.Db.GoodsReceiptLines.Should().HaveCount(1);
    }

    [Fact]
    public async Task UpdateGoodsReceipt_WhenPosted_ReturnsValidation()
    {
        var world = new World();
        var supplier = world.SeedSupplier();
        var (order, lines) = world.SeedSentOrder(supplier);
        var receipt = await world.PostGrnAsync(order, lines, 10m);
        var poLine = lines[0];

        var result = await world.UpdateGoodsReceiptHandler().Handle(new UpdateGoodsReceiptCommand(
            receipt.Id, new CreateGoodsReceiptRequest("GRN-1001", order.Id, Guid.NewGuid(), Today, null,
                new[] { new CreateGoodsReceiptLineItem(poLine.Id, poLine.SkuId, 5m, 5m, null) })),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    // -- SupplierInvoice commands ------------------------------------------

    [Fact]
    public async Task CreateSupplierInvoice_WithValidInput_SucceedsAsReceivedWithNoOutboxRow()
    {
        var world = new World();
        var supplier = world.SeedSupplier();
        var (order, _) = world.SeedSentOrder(supplier);

        var result = await world.CreateSupplierInvoiceHandler().Handle(new CreateSupplierInvoiceCommand(
            new CreateSupplierInvoiceRequest("INV-SUP-1", supplier.Id, order.Id, Today, 1780m, 0m)),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.InvoiceNumber.Should().Be("INV-SUP-1");
        result.Value!.Id.Should().NotBe(Guid.Empty);
        result.Value!.Status.Should().Be(SupplierInvoice.Received);
        world.Db.SupplierInvoices.Should().HaveCount(1);
        world.Outbox.Written.Should().BeEmpty();
        world.Uow.SaveChangesCalls.Should().Be(1);
    }

    [Fact]
    public async Task CreateSupplierInvoice_WithDuplicateNumber_ReturnsConflict()
    {
        var world = new World();
        var supplier = world.SeedSupplier();
        var handler = world.CreateSupplierInvoiceHandler();
        var request = new CreateSupplierInvoiceRequest("INV-SUP-1", supplier.Id, null, Today, 100m, 0m);
        var first = await handler.Handle(new CreateSupplierInvoiceCommand(request), CancellationToken.None);
        first.IsSuccess.Should().BeTrue();

        var second = await handler.Handle(new CreateSupplierInvoiceCommand(request), CancellationToken.None);

        second.IsFailure.Should().BeTrue();
        second.Error!.Code.Should().Be("conflict");
        world.Db.SupplierInvoices.Should().HaveCount(1);
    }

    [Fact]
    public async Task CreateSupplierInvoice_WithUnknownSupplier_ReturnsValidation()
    {
        var world = new World();

        var result = await world.CreateSupplierInvoiceHandler().Handle(new CreateSupplierInvoiceCommand(
            new CreateSupplierInvoiceRequest("INV-SUP-1", Guid.NewGuid(), null, Today, 100m, 0m)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        result.Error!.Message.Should().Contain("Supplier does not exist");
    }

    [Fact]
    public async Task CreateSupplierInvoice_WithUnknownPurchaseOrder_ReturnsValidation()
    {
        var world = new World();
        var supplier = world.SeedSupplier();

        var result = await world.CreateSupplierInvoiceHandler().Handle(new CreateSupplierInvoiceCommand(
            new CreateSupplierInvoiceRequest("INV-SUP-1", supplier.Id, Guid.NewGuid(), Today, 100m, 0m)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        result.Error!.Message.Should().Contain("Purchase order does not exist");
    }

    [Fact]
    public async Task MatchSupplierInvoice_ExactAmount_MatchesAndWritesMatchedOutboxRow()
    {
        var world = new World();
        var supplier = world.SeedSupplier();
        var (order, lines) = world.SeedSentOrder(supplier);
        var receipt = await world.PostGrnAsync(order, lines, 10m);
        var invoice = world.SeedSupplierInvoice(supplier, order, 990m);

        var result = await world.MatchSupplierInvoiceHandler().Handle(
            new MatchSupplierInvoiceCommand(invoice.Id, new MatchSupplierInvoiceRequest(receipt.Id)),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(ThreeWayMatch.Matched);
        result.Value!.VarianceAmount.Should().Be(0m);
        result.Value!.PoId.Should().Be(order.Id);
        result.Value!.GrnId.Should().Be(receipt.Id);
        result.Value!.InvoiceId.Should().Be(invoice.Id);
        invoice.Status.Should().Be(SupplierInvoice.Matched);
        world.Db.ThreeWayMatches.Should().HaveCount(1);
        world.Outbox.Written.Should().ContainSingle(w =>
            w.EventType == "ProcurementInvoiceMatched" && w.AggregateId == invoice.Id);
        var payload = (ProcurementInvoiceMatched)world.Outbox.Written.Single().Payload;
        payload.VarianceAmount.Should().Be(0m);
        payload.InvoiceNumber.Should().Be(invoice.InvoiceNumber);
    }

    [Fact]
    public async Task MatchSupplierInvoice_Variance_MismatchesAndWritesMismatchOutboxRow()
    {
        var world = new World();
        var supplier = world.SeedSupplier();
        var (order, lines) = world.SeedSentOrder(supplier);
        var receipt = await world.PostGrnAsync(order, lines, 10m);
        var invoice = world.SeedSupplierInvoice(supplier, order, 1000m);

        var result = await world.MatchSupplierInvoiceHandler().Handle(
            new MatchSupplierInvoiceCommand(invoice.Id, new MatchSupplierInvoiceRequest(receipt.Id)),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(ThreeWayMatch.Mismatch);
        result.Value!.VarianceAmount.Should().Be(10m);
        invoice.Status.Should().Be(SupplierInvoice.Mismatched);
        world.Outbox.Written.Should().ContainSingle(w =>
            w.EventType == "ProcurementInvoiceMismatch" && w.AggregateId == invoice.Id);
        var payload = (ProcurementInvoiceMismatch)world.Outbox.Written.Single().Payload;
        payload.VarianceAmount.Should().Be(10m);
    }

    [Fact]
    public async Task MatchSupplierInvoice_SameTripleTwice_ReturnsConflict()
    {
        var world = new World();
        var supplier = world.SeedSupplier();
        var (order, lines) = world.SeedSentOrder(supplier);
        var receipt = await world.PostGrnAsync(order, lines, 10m);
        var invoice = world.SeedSupplierInvoice(supplier, order, 990m);
        var handler = world.MatchSupplierInvoiceHandler();
        var first = await handler.Handle(
            new MatchSupplierInvoiceCommand(invoice.Id, new MatchSupplierInvoiceRequest(receipt.Id)),
            CancellationToken.None);
        first.IsSuccess.Should().BeTrue();

        var second = await handler.Handle(
            new MatchSupplierInvoiceCommand(invoice.Id, new MatchSupplierInvoiceRequest(receipt.Id)),
            CancellationToken.None);

        second.IsFailure.Should().BeTrue();
        second.Error!.Code.Should().Be("conflict");
        world.Db.ThreeWayMatches.Should().HaveCount(1);
    }

    [Fact]
    public async Task MatchSupplierInvoice_MismatchedInvoice_CanMatchAgainAgainstAnotherReceipt()
    {
        var world = new World();
        var supplier = world.SeedSupplier();
        var (order, lines) = world.SeedSentOrder(supplier, "PO-2001", 10m, 99m);
        var firstReceipt = await world.PostGrnAsync(order, lines, 6m, "GRN-1001");
        // Invoice 396: first receipt expects 6 × 99 = 594 (variance -198,
        // mismatch), second receipt expects 4 × 99 = 396 (variance 0, match).
        var invoice = world.SeedSupplierInvoice(supplier, order, 396m);
        var handler = world.MatchSupplierInvoiceHandler();
        var first = await handler.Handle(
            new MatchSupplierInvoiceCommand(invoice.Id, new MatchSupplierInvoiceRequest(firstReceipt.Id)),
            CancellationToken.None);
        first.IsSuccess.Should().BeTrue();
        first.Value!.Status.Should().Be(ThreeWayMatch.Mismatch);
        var secondReceipt = await world.PostGrnAsync(order, lines, 4m, "GRN-1002");

        var second = await handler.Handle(
            new MatchSupplierInvoiceCommand(invoice.Id, new MatchSupplierInvoiceRequest(secondReceipt.Id)),
            CancellationToken.None);

        second.IsSuccess.Should().BeTrue();
        second.Value!.Status.Should().Be(ThreeWayMatch.Matched);
        second.Value!.VarianceAmount.Should().Be(0m);
        invoice.Status.Should().Be(SupplierInvoice.Matched);
        world.Db.ThreeWayMatches.Should().HaveCount(2);
    }

    [Fact]
    public async Task MatchSupplierInvoice_AgainstDraftReceipt_ReturnsValidation()
    {
        var world = new World();
        var supplier = world.SeedSupplier();
        var (order, lines) = world.SeedSentOrder(supplier);
        var receipt = world.SeedGoodsReceipt(order, lines, 10m, 10m);
        var invoice = world.SeedSupplierInvoice(supplier, order, 990m);

        var result = await world.MatchSupplierInvoiceHandler().Handle(
            new MatchSupplierInvoiceCommand(invoice.Id, new MatchSupplierInvoiceRequest(receipt.Id)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        result.Error!.Message.Should().Contain("POSTED");
    }

    [Fact]
    public async Task MatchSupplierInvoice_InvoiceWithoutPurchaseOrder_ReturnsValidation()
    {
        var world = new World();
        var supplier = world.SeedSupplier();
        var (order, lines) = world.SeedSentOrder(supplier);
        var receipt = await world.PostGrnAsync(order, lines, 10m);
        var invoice = world.SeedSupplierInvoice(supplier, null, 990m);

        var result = await world.MatchSupplierInvoiceHandler().Handle(
            new MatchSupplierInvoiceCommand(invoice.Id, new MatchSupplierInvoiceRequest(receipt.Id)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        result.Error!.Message.Should().Contain("not linked to a purchase order");
    }

    [Fact]
    public async Task MatchSupplierInvoice_WithUnknownInvoice_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.MatchSupplierInvoiceHandler().Handle(
            new MatchSupplierInvoiceCommand(Guid.NewGuid(), new MatchSupplierInvoiceRequest(Guid.NewGuid())),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task ApproveSupplierInvoice_WhenMatched_SucceedsAndWritesApprovedOutboxRow()
    {
        var world = new World();
        var supplier = world.SeedSupplier();
        var (order, lines) = world.SeedSentOrder(supplier);
        var receipt = await world.PostGrnAsync(order, lines, 10m);
        var invoice = world.SeedSupplierInvoice(supplier, order, 990m);
        await world.MatchSupplierInvoiceHandler().Handle(
            new MatchSupplierInvoiceCommand(invoice.Id, new MatchSupplierInvoiceRequest(receipt.Id)),
            CancellationToken.None);
        world.Outbox.Written.Clear();

        var result = await world.ApproveSupplierInvoiceHandler().Handle(
            new ApproveSupplierInvoiceCommand(invoice.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(SupplierInvoice.Approved);
        world.Outbox.Written.Should().ContainSingle(w =>
            w.EventType == "ProcurementInvoiceApproved" && w.AggregateId == invoice.Id);
        var payload = (ProcurementInvoiceApproved)world.Outbox.Written.Single().Payload;
        payload.Amount.Should().Be(990m);
    }

    [Fact]
    public async Task ApproveSupplierInvoice_WhenReceived_ReturnsValidation()
    {
        var world = new World();
        var supplier = world.SeedSupplier();
        var (order, _) = world.SeedSentOrder(supplier);
        var invoice = world.SeedSupplierInvoice(supplier, order, 990m);

        var result = await world.ApproveSupplierInvoiceHandler().Handle(
            new ApproveSupplierInvoiceCommand(invoice.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task ApproveSupplierInvoice_WhenMismatchedUnresolved_ReturnsValidation()
    {
        var world = new World();
        var supplier = world.SeedSupplier();
        var (order, lines) = world.SeedSentOrder(supplier);
        var receipt = await world.PostGrnAsync(order, lines, 10m);
        var invoice = world.SeedSupplierInvoice(supplier, order, 1000m);
        await world.MatchSupplierInvoiceHandler().Handle(
            new MatchSupplierInvoiceCommand(invoice.Id, new MatchSupplierInvoiceRequest(receipt.Id)),
            CancellationToken.None);

        var result = await world.ApproveSupplierInvoiceHandler().Handle(
            new ApproveSupplierInvoiceCommand(invoice.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        result.Error!.Message.Should().Contain("resolves the mismatch");
    }

    [Fact]
    public async Task ApproveSupplierInvoice_WhenMismatchedResolved_Succeeds()
    {
        var world = new World();
        var supplier = world.SeedSupplier();
        var (order, lines) = world.SeedSentOrder(supplier);
        var receipt = await world.PostGrnAsync(order, lines, 10m);
        var invoice = world.SeedSupplierInvoice(supplier, order, 1000m);
        await world.MatchSupplierInvoiceHandler().Handle(
            new MatchSupplierInvoiceCommand(invoice.Id, new MatchSupplierInvoiceRequest(receipt.Id)),
            CancellationToken.None);
        var match = world.Db.ThreeWayMatches.Single();
        await world.ResolveThreeWayMismatchHandler().Handle(
            new ResolveThreeWayMismatchCommand(match.Id, Guid.NewGuid()), CancellationToken.None);

        var result = await world.ApproveSupplierInvoiceHandler().Handle(
            new ApproveSupplierInvoiceCommand(invoice.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(SupplierInvoice.Approved);
    }

    [Fact]
    public async Task MarkSupplierInvoicePaid_WhenApproved_Succeeds()
    {
        var world = new World();
        var supplier = world.SeedSupplier();
        var (order, lines) = world.SeedSentOrder(supplier);
        var receipt = await world.PostGrnAsync(order, lines, 10m);
        var invoice = world.SeedSupplierInvoice(supplier, order, 990m);
        await world.MatchSupplierInvoiceHandler().Handle(
            new MatchSupplierInvoiceCommand(invoice.Id, new MatchSupplierInvoiceRequest(receipt.Id)),
            CancellationToken.None);
        await world.ApproveSupplierInvoiceHandler().Handle(
            new ApproveSupplierInvoiceCommand(invoice.Id), CancellationToken.None);

        var result = await world.MarkSupplierInvoicePaidHandler().Handle(
            new MarkSupplierInvoicePaidCommand(invoice.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(SupplierInvoice.Paid);
    }

    [Fact]
    public async Task MarkSupplierInvoicePaid_WhenMatched_ReturnsValidation()
    {
        var world = new World();
        var supplier = world.SeedSupplier();
        var (order, lines) = world.SeedSentOrder(supplier);
        var receipt = await world.PostGrnAsync(order, lines, 10m);
        var invoice = world.SeedSupplierInvoice(supplier, order, 990m);
        await world.MatchSupplierInvoiceHandler().Handle(
            new MatchSupplierInvoiceCommand(invoice.Id, new MatchSupplierInvoiceRequest(receipt.Id)),
            CancellationToken.None);

        var result = await world.MarkSupplierInvoicePaidHandler().Handle(
            new MarkSupplierInvoicePaidCommand(invoice.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task MarkSupplierInvoicePaid_WithUnknownId_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.MarkSupplierInvoicePaidHandler().Handle(
            new MarkSupplierInvoicePaidCommand(Guid.NewGuid()), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    // -- SupplierReturn commands -------------------------------------------

    [Fact]
    public async Task CreateSupplierReturn_WithValidInput_SucceedsAsDraftWithNoOutboxRow()
    {
        var world = new World();
        var supplier = world.SeedSupplier();
        var (order, lines) = world.SeedSentOrder(supplier);
        var receipt = await world.PostGrnAsync(order, lines, 10m);
        var skuId = lines[0].SkuId;

        var result = await world.CreateSupplierReturnHandler().Handle(new CreateSupplierReturnCommand(
            new CreateSupplierReturnRequest(receipt.Id, skuId, 2m, "DAMAGED")), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(SupplierReturn.Draft);
        result.Value!.Qty.Should().Be(2m);
        result.Value!.ReasonCode.Should().Be("DAMAGED");
        // L11: the store is copied from the GRN at create.
        result.Value!.StoreId.Should().Be(receipt.StoreId);
        world.Db.SupplierReturns.Should().HaveCount(1);
        // No supplier-return event at create (the seed GRN post's
        // ProcurementGoodsReceived row is already in the outbox).
        world.Outbox.Written.Should().NotContain(w =>
            w.EventType == "ProcurementSupplierReturnCompleted");
    }

    [Fact]
    public async Task CreateSupplierReturn_OverAcceptedQuantity_ReturnsValidation()
    {
        var world = new World();
        var supplier = world.SeedSupplier();
        var (order, lines) = world.SeedSentOrder(supplier);
        var receipt = await world.PostGrnAsync(order, lines, 8m);
        var skuId = lines[0].SkuId;

        var result = await world.CreateSupplierReturnHandler().Handle(new CreateSupplierReturnCommand(
            new CreateSupplierReturnRequest(receipt.Id, skuId, 9m, "DAMAGED")), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        result.Error!.Message.Should().Contain("accepted 8");
        world.Db.SupplierReturns.Should().BeEmpty();
    }

    [Fact]
    public async Task CreateSupplierReturn_SkuNotOnReceipt_ReturnsValidation()
    {
        var world = new World();
        var supplier = world.SeedSupplier();
        var (order, lines) = world.SeedSentOrder(supplier);
        var receipt = await world.PostGrnAsync(order, lines, 10m);

        var result = await world.CreateSupplierReturnHandler().Handle(new CreateSupplierReturnCommand(
            new CreateSupplierReturnRequest(receipt.Id, Guid.NewGuid(), 1m, "DAMAGED")), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        result.Error!.Message.Should().Contain("not received on the goods receipt");
    }

    [Fact]
    public async Task CreateSupplierReturn_AgainstDraftReceipt_ReturnsValidation()
    {
        var world = new World();
        var supplier = world.SeedSupplier();
        var (order, lines) = world.SeedSentOrder(supplier);
        var receipt = world.SeedGoodsReceipt(order, lines, 8m, 8m);
        var skuId = lines[0].SkuId;

        var result = await world.CreateSupplierReturnHandler().Handle(new CreateSupplierReturnCommand(
            new CreateSupplierReturnRequest(receipt.Id, skuId, 1m, "DAMAGED")), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        result.Error!.Message.Should().Contain("POSTED");
    }

    [Fact]
    public async Task ApproveSupplierReturn_FromDraft_Succeeds()
    {
        var world = new World();
        var supplier = world.SeedSupplier();
        var (order, lines) = world.SeedSentOrder(supplier);
        var receipt = await world.PostGrnAsync(order, lines, 10m);
        var supplierReturn = world.SeedSupplierReturn(receipt, lines[0].SkuId, 2m);

        var result = await world.ApproveSupplierReturnHandler().Handle(
            new ApproveSupplierReturnCommand(supplierReturn.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(SupplierReturn.Approved);
    }

    [Fact]
    public async Task ApproveSupplierReturn_Twice_ReturnsValidation()
    {
        var world = new World();
        var supplier = world.SeedSupplier();
        var (order, lines) = world.SeedSentOrder(supplier);
        var receipt = await world.PostGrnAsync(order, lines, 10m);
        var supplierReturn = world.SeedSupplierReturn(receipt, lines[0].SkuId, 2m);
        await world.ApproveSupplierReturnHandler().Handle(
            new ApproveSupplierReturnCommand(supplierReturn.Id), CancellationToken.None);

        var result = await world.ApproveSupplierReturnHandler().Handle(
            new ApproveSupplierReturnCommand(supplierReturn.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task CompleteSupplierReturn_WhenApproved_SucceedsAndWritesOutboxRow()
    {
        var world = new World();
        var supplier = world.SeedSupplier();
        var (order, lines) = world.SeedSentOrder(supplier);
        var receipt = await world.PostGrnAsync(order, lines, 10m);
        var supplierReturn = world.SeedSupplierReturn(receipt, lines[0].SkuId, 2m);
        await world.ApproveSupplierReturnHandler().Handle(
            new ApproveSupplierReturnCommand(supplierReturn.Id), CancellationToken.None);

        var result = await world.CompleteSupplierReturnHandler().Handle(
            new CompleteSupplierReturnCommand(supplierReturn.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(SupplierReturn.Completed);
        world.Outbox.Written.Should().ContainSingle(w =>
            w.EventType == "ProcurementSupplierReturnCompleted" && w.AggregateId == supplierReturn.Id);
        var payload = (ProcurementSupplierReturnCompleted)world.Outbox.Written
            .Single(w => w.EventType == "ProcurementSupplierReturnCompleted").Payload;
        payload.SkuId.Should().Be(lines[0].SkuId);
        payload.Qty.Should().Be(2m);
        // L11: the event names the GRN's store so Inventory posts out of it.
        payload.StoreId.Should().Be(receipt.StoreId);
        payload.GoodsReceiptId.Should().Be(receipt.Id);
    }

    [Fact]
    public async Task CompleteSupplierReturn_FromDraft_ReturnsValidation()
    {
        var world = new World();
        var supplier = world.SeedSupplier();
        var (order, lines) = world.SeedSentOrder(supplier);
        var receipt = await world.PostGrnAsync(order, lines, 10m);
        var supplierReturn = world.SeedSupplierReturn(receipt, lines[0].SkuId, 2m);

        var result = await world.CompleteSupplierReturnHandler().Handle(
            new CompleteSupplierReturnCommand(supplierReturn.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        world.Outbox.Written.Should().NotContain(w =>
            w.EventType == "ProcurementSupplierReturnCompleted");
    }

    [Fact]
    public async Task CreateSupplierReturn_SecondFullQuantity_AfterFirstApproved_ReturnsValidation()
    {
        // L11 cumulative cap: the first return commits the full accepted
        // quantity once approved, so a second full-quantity create is
        // rejected instead of letting completion post out more than the GRN
        // posted in.
        var world = new World();
        var supplier = world.SeedSupplier();
        var (order, lines) = world.SeedSentOrder(supplier);
        var receipt = await world.PostGrnAsync(order, lines, 10m);
        var skuId = lines[0].SkuId;
        var first = await world.CreateSupplierReturnHandler().Handle(new CreateSupplierReturnCommand(
            new CreateSupplierReturnRequest(receipt.Id, skuId, 10m, "DAMAGED")), CancellationToken.None);
        first.IsSuccess.Should().BeTrue();
        var approved = await world.ApproveSupplierReturnHandler().Handle(
            new ApproveSupplierReturnCommand(first.Value!.Id), CancellationToken.None);
        approved.IsSuccess.Should().BeTrue();

        var second = await world.CreateSupplierReturnHandler().Handle(new CreateSupplierReturnCommand(
            new CreateSupplierReturnRequest(receipt.Id, skuId, 10m, "DAMAGED")), CancellationToken.None);

        second.IsFailure.Should().BeTrue();
        second.Error!.Code.Should().Be("validation");
        second.Error!.Message.Should().Contain("accepted 10");
        world.Db.SupplierReturns.Should().HaveCount(1);
    }

    [Fact]
    public async Task ApproveSupplierReturn_SecondFullQuantityDraft_ReturnsValidation()
    {
        // DRAFTs do not count against the cap (no cancel/delete exists for
        // one), so both full-quantity drafts can be created — but only the
        // first approval commits; the second is rejected at approve.
        var world = new World();
        var supplier = world.SeedSupplier();
        var (order, lines) = world.SeedSentOrder(supplier);
        var receipt = await world.PostGrnAsync(order, lines, 10m);
        var skuId = lines[0].SkuId;
        var first = await world.CreateSupplierReturnHandler().Handle(new CreateSupplierReturnCommand(
            new CreateSupplierReturnRequest(receipt.Id, skuId, 10m, "DAMAGED")), CancellationToken.None);
        var second = await world.CreateSupplierReturnHandler().Handle(new CreateSupplierReturnCommand(
            new CreateSupplierReturnRequest(receipt.Id, skuId, 10m, "DAMAGED")), CancellationToken.None);
        first.IsSuccess.Should().BeTrue();
        second.IsSuccess.Should().BeTrue();

        var firstApproved = await world.ApproveSupplierReturnHandler().Handle(
            new ApproveSupplierReturnCommand(first.Value!.Id), CancellationToken.None);
        var secondApproved = await world.ApproveSupplierReturnHandler().Handle(
            new ApproveSupplierReturnCommand(second.Value!.Id), CancellationToken.None);

        firstApproved.IsSuccess.Should().BeTrue();
        secondApproved.IsFailure.Should().BeTrue();
        secondApproved.Error!.Code.Should().Be("validation");
        world.Db.SupplierReturns.Single(r => r.Id == second.Value!.Id)
            .Status.Should().Be(SupplierReturn.Draft);
    }

    [Fact]
    public async Task CreateSupplierReturn_PartialQuantities_UpToAccepted_Succeed_ThenCapBites()
    {
        // 6 approved + 4 created = the accepted 10 exactly; one more unit
        // against the same GRN/SKU exceeds the cumulative cap.
        var world = new World();
        var supplier = world.SeedSupplier();
        var (order, lines) = world.SeedSentOrder(supplier);
        var receipt = await world.PostGrnAsync(order, lines, 10m);
        var skuId = lines[0].SkuId;
        var first = await world.CreateSupplierReturnHandler().Handle(new CreateSupplierReturnCommand(
            new CreateSupplierReturnRequest(receipt.Id, skuId, 6m, "DAMAGED")), CancellationToken.None);
        await world.ApproveSupplierReturnHandler().Handle(
            new ApproveSupplierReturnCommand(first.Value!.Id), CancellationToken.None);

        var second = await world.CreateSupplierReturnHandler().Handle(new CreateSupplierReturnCommand(
            new CreateSupplierReturnRequest(receipt.Id, skuId, 4m, "DAMAGED")), CancellationToken.None);
        var third = await world.CreateSupplierReturnHandler().Handle(new CreateSupplierReturnCommand(
            new CreateSupplierReturnRequest(receipt.Id, skuId, 5m, "DAMAGED")), CancellationToken.None);

        second.IsSuccess.Should().BeTrue();
        third.IsFailure.Should().BeTrue();
        third.Error!.Code.Should().Be("validation");
    }

    // -- ThreeWayMatch commands --------------------------------------------

    [Fact]
    public async Task ResolveThreeWayMismatch_WhenMismatch_RecordsResolverKeepsMismatchStatus()
    {
        var world = new World();
        var supplier = world.SeedSupplier();
        var (order, lines) = world.SeedSentOrder(supplier);
        var receipt = await world.PostGrnAsync(order, lines, 10m);
        var invoice = world.SeedSupplierInvoice(supplier, order, 1000m);
        await world.MatchSupplierInvoiceHandler().Handle(
            new MatchSupplierInvoiceCommand(invoice.Id, new MatchSupplierInvoiceRequest(receipt.Id)),
            CancellationToken.None);
        var match = world.Db.ThreeWayMatches.Single();
        var resolver = Guid.NewGuid();

        var result = await world.ResolveThreeWayMismatchHandler().Handle(
            new ResolveThreeWayMismatchCommand(match.Id, resolver), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(ThreeWayMatch.Mismatch);
        result.Value!.ResolvedBy.Should().Be(resolver);
        match.IsResolved.Should().BeTrue();
    }

    [Fact]
    public async Task ResolveThreeWayMismatch_WhenMatched_ReturnsValidation()
    {
        var world = new World();
        var supplier = world.SeedSupplier();
        var (order, lines) = world.SeedSentOrder(supplier);
        var receipt = await world.PostGrnAsync(order, lines, 10m);
        var invoice = world.SeedSupplierInvoice(supplier, order, 990m);
        await world.MatchSupplierInvoiceHandler().Handle(
            new MatchSupplierInvoiceCommand(invoice.Id, new MatchSupplierInvoiceRequest(receipt.Id)),
            CancellationToken.None);
        var match = world.Db.ThreeWayMatches.Single();

        var result = await world.ResolveThreeWayMismatchHandler().Handle(
            new ResolveThreeWayMismatchCommand(match.Id, Guid.NewGuid()), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task ResolveThreeWayMismatch_Twice_ReturnsValidation()
    {
        var world = new World();
        var supplier = world.SeedSupplier();
        var (order, lines) = world.SeedSentOrder(supplier);
        var receipt = await world.PostGrnAsync(order, lines, 10m);
        var invoice = world.SeedSupplierInvoice(supplier, order, 1000m);
        await world.MatchSupplierInvoiceHandler().Handle(
            new MatchSupplierInvoiceCommand(invoice.Id, new MatchSupplierInvoiceRequest(receipt.Id)),
            CancellationToken.None);
        var match = world.Db.ThreeWayMatches.Single();
        var handler = world.ResolveThreeWayMismatchHandler();
        var first = await handler.Handle(
            new ResolveThreeWayMismatchCommand(match.Id, Guid.NewGuid()), CancellationToken.None);
        first.IsSuccess.Should().BeTrue();

        var second = await handler.Handle(
            new ResolveThreeWayMismatchCommand(match.Id, Guid.NewGuid()), CancellationToken.None);

        second.IsFailure.Should().BeTrue();
        second.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task ResolveThreeWayMismatch_WithUnknownId_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.ResolveThreeWayMismatchHandler().Handle(
            new ResolveThreeWayMismatchCommand(Guid.NewGuid(), Guid.NewGuid()), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    // -- Queries -------------------------------------------------------------

    [Fact]
    public async Task GetSupplierById_WhenFound_ReturnsSupplier()
    {
        var world = new World();
        var supplier = world.SeedSupplier();

        var result = await world.GetSupplierByIdHandler().Handle(
            new GetSupplierByIdQuery(supplier.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Id.Should().Be(supplier.Id);
        result.Value!.Code.Should().Be(supplier.Code);
    }

    [Fact]
    public async Task GetSupplierById_WhenMissing_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.GetSupplierByIdHandler().Handle(
            new GetSupplierByIdQuery(Guid.NewGuid()), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task ListSuppliers_ReturnsSeededRowsPaged()
    {
        var world = new World();
        world.SeedSupplier("SUP-1");
        world.SeedSupplier("SUP-2");

        var result = await world.ListSuppliersHandler().Handle(
            new ListSuppliersQuery(new PaginationParams(1, 20), null, null), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Total.Should().Be(2);
        result.Value!.Items.Should().HaveCount(2);
        result.Value!.Page.Should().Be(1);
        result.Value!.PageSize.Should().Be(20);
    }

    [Fact]
    public async Task ListSuppliers_FilterByStatus_ReturnsOnlyMatching()
    {
        var world = new World();
        world.SeedSupplier("SUP-1");
        var inactive = world.SeedSupplier("SUP-2");
        inactive.Deactivate();

        var result = await world.ListSuppliersHandler().Handle(
            new ListSuppliersQuery(new PaginationParams(1, 20), null, Supplier.Inactive),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Total.Should().Be(1);
        result.Value!.Items.Single().Code.Should().Be("SUP-2");
    }

    [Fact]
    public async Task ListSuppliers_SearchByCode_ReturnsMatching()
    {
        var world = new World();
        world.SeedSupplier("SUP-ANAYA");
        world.SeedSupplier("SUP-OTHER");

        var result = await world.ListSuppliersHandler().Handle(
            new ListSuppliersQuery(new PaginationParams(1, 20), "anaya", null),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Total.Should().Be(1);
        result.Value!.Items.Single().Code.Should().Be("SUP-ANAYA");
    }

    [Fact]
    public async Task GetPurchaseOrderById_WhenFound_ReturnsOrderWithLines()
    {
        var world = new World();
        var supplier = world.SeedSupplier();
        var (order, _) = world.SeedPurchaseOrder(supplier);

        var result = await world.GetPurchaseOrderByIdHandler().Handle(
            new GetPurchaseOrderByIdQuery(order.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Id.Should().Be(order.Id);
        result.Value!.Lines.Should().HaveCount(1);
        result.Value!.TotalAmount.Should().Be(10m * 99m);
    }

    [Fact]
    public async Task GetPurchaseOrderById_WhenMissing_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.GetPurchaseOrderByIdHandler().Handle(
            new GetPurchaseOrderByIdQuery(Guid.NewGuid()), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task ListPurchaseOrders_FilterBySupplier_ReturnsOnlyThatSuppliersOrders()
    {
        var world = new World();
        var first = world.SeedSupplier("SUP-1");
        var second = world.SeedSupplier("SUP-2");
        world.SeedPurchaseOrder(first, "PO-2001");
        world.SeedPurchaseOrder(second, "PO-2002");

        var result = await world.ListPurchaseOrdersHandler().Handle(
            new ListPurchaseOrdersQuery(new PaginationParams(1, 20), second.Id, null, null, null),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Total.Should().Be(1);
        result.Value!.Items.Single().PoNumber.Should().Be("PO-2002");
    }

    [Fact]
    public async Task ListPurchaseOrders_FilterByStatus_ReturnsOnlyMatching()
    {
        var world = new World();
        var supplier = world.SeedSupplier();
        world.SeedPurchaseOrder(supplier, "PO-2001");
        world.SeedSentOrder(supplier, "PO-2002");

        var result = await world.ListPurchaseOrdersHandler().Handle(
            new ListPurchaseOrdersQuery(new PaginationParams(1, 20), null, null, PurchaseOrder.Sent, null),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Total.Should().Be(1);
        result.Value!.Items.Single().PoNumber.Should().Be("PO-2002");
    }

    [Fact]
    public async Task ListPurchaseOrders_SearchByPoNumber_ReturnsMatching()
    {
        var world = new World();
        var supplier = world.SeedSupplier();
        world.SeedPurchaseOrder(supplier, "PO-2001");
        world.SeedPurchaseOrder(supplier, "PO-3001");

        var result = await world.ListPurchaseOrdersHandler().Handle(
            new ListPurchaseOrdersQuery(new PaginationParams(1, 20), null, null, null, "3001"),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Total.Should().Be(1);
        result.Value!.Items.Single().PoNumber.Should().Be("PO-3001");
    }

    [Fact]
    public async Task ListPurchaseOrders_ListResponse_HasEmptyLines()
    {
        var world = new World();
        var supplier = world.SeedSupplier();
        world.SeedPurchaseOrder(supplier);

        var result = await world.ListPurchaseOrdersHandler().Handle(
            new ListPurchaseOrdersQuery(new PaginationParams(1, 20), null, null, null, null),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Items.Single().Lines.Should().BeEmpty();
    }

    [Fact]
    public async Task GetGoodsReceiptById_WhenFound_ReturnsReceiptWithLines()
    {
        var world = new World();
        var supplier = world.SeedSupplier();
        var (order, lines) = world.SeedSentOrder(supplier);
        var receipt = world.SeedGoodsReceipt(order, lines, 8m, 8m);

        var result = await world.GetGoodsReceiptByIdHandler().Handle(
            new GetGoodsReceiptByIdQuery(receipt.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Id.Should().Be(receipt.Id);
        result.Value!.Lines.Should().HaveCount(1);
    }

    [Fact]
    public async Task GetGoodsReceiptById_WhenMissing_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.GetGoodsReceiptByIdHandler().Handle(
            new GetGoodsReceiptByIdQuery(Guid.NewGuid()), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task ListGoodsReceipts_FilterByPurchaseOrder_ReturnsOnlyThatOrdersReceipts()
    {
        var world = new World();
        var supplier = world.SeedSupplier();
        var (first, firstLines) = world.SeedSentOrder(supplier, "PO-2001");
        var (second, secondLines) = world.SeedSentOrder(supplier, "PO-2002");
        world.SeedGoodsReceipt(first, firstLines, 8m, 8m, "GRN-1001");
        world.SeedGoodsReceipt(second, secondLines, 8m, 8m, "GRN-1002");

        var result = await world.ListGoodsReceiptsHandler().Handle(
            new ListGoodsReceiptsQuery(new PaginationParams(1, 20), second.Id, null, null, null),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Total.Should().Be(1);
        result.Value!.Items.Single().GrnNumber.Should().Be("GRN-1002");
    }

    [Fact]
    public async Task ListGoodsReceipts_FilterByStatus_ReturnsOnlyMatching()
    {
        var world = new World();
        var supplier = world.SeedSupplier();
        var (order, lines) = world.SeedSentOrder(supplier);
        world.SeedGoodsReceipt(order, lines, 8m, 8m, "GRN-1001");
        await world.PostGrnAsync(order, lines, 10m, "GRN-1002");

        var result = await world.ListGoodsReceiptsHandler().Handle(
            new ListGoodsReceiptsQuery(new PaginationParams(1, 20), null, null, GoodsReceipt.Posted, null),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Total.Should().Be(1);
        result.Value!.Items.Single().GrnNumber.Should().Be("GRN-1002");
    }

    [Fact]
    public async Task GetSupplierInvoiceById_WhenFound_ReturnsInvoice()
    {
        var world = new World();
        var supplier = world.SeedSupplier();
        var (order, _) = world.SeedSentOrder(supplier);
        var invoice = world.SeedSupplierInvoice(supplier, order, 990m);

        var result = await world.GetSupplierInvoiceByIdHandler().Handle(
            new GetSupplierInvoiceByIdQuery(invoice.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Id.Should().Be(invoice.Id);
        result.Value!.Amount.Should().Be(990m);
    }

    [Fact]
    public async Task GetSupplierInvoiceById_WhenMissing_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.GetSupplierInvoiceByIdHandler().Handle(
            new GetSupplierInvoiceByIdQuery(Guid.NewGuid()), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task ListSupplierInvoices_FilterByStatus_ReturnsOnlyMatching()
    {
        var world = new World();
        var supplier = world.SeedSupplier();
        var (order, lines) = world.SeedSentOrder(supplier);
        var receipt = await world.PostGrnAsync(order, lines, 10m);
        var matched = world.SeedSupplierInvoice(supplier, order, 990m, "INV-MATCHED");
        world.SeedSupplierInvoice(supplier, order, 500m, "INV-RECEIVED");
        await world.MatchSupplierInvoiceHandler().Handle(
            new MatchSupplierInvoiceCommand(matched.Id, new MatchSupplierInvoiceRequest(receipt.Id)),
            CancellationToken.None);

        var result = await world.ListSupplierInvoicesHandler().Handle(
            new ListSupplierInvoicesQuery(new PaginationParams(1, 20), null, null, SupplierInvoice.Matched, null),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Total.Should().Be(1);
        result.Value!.Items.Single().InvoiceNumber.Should().Be("INV-MATCHED");
    }

    [Fact]
    public async Task GetSupplierReturnById_WhenFound_ReturnsReturn()
    {
        var world = new World();
        var supplier = world.SeedSupplier();
        var (order, lines) = world.SeedSentOrder(supplier);
        var receipt = await world.PostGrnAsync(order, lines, 10m);
        var supplierReturn = world.SeedSupplierReturn(receipt, lines[0].SkuId, 2m);

        var result = await world.GetSupplierReturnByIdHandler().Handle(
            new GetSupplierReturnByIdQuery(supplierReturn.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Id.Should().Be(supplierReturn.Id);
        result.Value!.Qty.Should().Be(2m);
    }

    [Fact]
    public async Task GetSupplierReturnById_WhenMissing_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.GetSupplierReturnByIdHandler().Handle(
            new GetSupplierReturnByIdQuery(Guid.NewGuid()), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task ListSupplierReturns_FilterByGoodsReceipt_ReturnsOnlyThatReceiptsReturns()
    {
        var world = new World();
        var supplier = world.SeedSupplier();
        var (order, lines) = world.SeedSentOrder(supplier);
        var first = await world.PostGrnAsync(order, lines, 6m, "GRN-1001");
        var second = await world.PostGrnAsync(order, lines, 4m, "GRN-1002");
        world.SeedSupplierReturn(first, lines[0].SkuId, 1m);
        world.SeedSupplierReturn(second, lines[0].SkuId, 1m);

        var result = await world.ListSupplierReturnsHandler().Handle(
            new ListSupplierReturnsQuery(new PaginationParams(1, 20), second.Id, null),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Total.Should().Be(1);
        result.Value!.Items.Single().GrnId.Should().Be(second.Id);
    }

    [Fact]
    public async Task GetThreeWayMatchById_WhenFound_ReturnsMatch()
    {
        var world = new World();
        var supplier = world.SeedSupplier();
        var (order, lines) = world.SeedSentOrder(supplier);
        var receipt = await world.PostGrnAsync(order, lines, 10m);
        var invoice = world.SeedSupplierInvoice(supplier, order, 990m);
        await world.MatchSupplierInvoiceHandler().Handle(
            new MatchSupplierInvoiceCommand(invoice.Id, new MatchSupplierInvoiceRequest(receipt.Id)),
            CancellationToken.None);
        var match = world.Db.ThreeWayMatches.Single();

        var result = await world.GetThreeWayMatchByIdHandler().Handle(
            new GetThreeWayMatchByIdQuery(match.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Id.Should().Be(match.Id);
        result.Value!.Status.Should().Be(ThreeWayMatch.Matched);
    }

    [Fact]
    public async Task GetThreeWayMatchById_WhenMissing_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.GetThreeWayMatchByIdHandler().Handle(
            new GetThreeWayMatchByIdQuery(Guid.NewGuid()), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task ListThreeWayMatches_FilterByStatus_ReturnsOnlyMatching()
    {
        var world = new World();
        var supplier = world.SeedSupplier();
        var (order, lines) = world.SeedSentOrder(supplier);
        var receipt = await world.PostGrnAsync(order, lines, 10m);
        var matched = world.SeedSupplierInvoice(supplier, order, 990m, "INV-MATCHED");
        var mismatched = world.SeedSupplierInvoice(supplier, order, 1000m, "INV-MISMATCH");
        await world.MatchSupplierInvoiceHandler().Handle(
            new MatchSupplierInvoiceCommand(matched.Id, new MatchSupplierInvoiceRequest(receipt.Id)),
            CancellationToken.None);
        await world.MatchSupplierInvoiceHandler().Handle(
            new MatchSupplierInvoiceCommand(mismatched.Id, new MatchSupplierInvoiceRequest(receipt.Id)),
            CancellationToken.None);

        var result = await world.ListThreeWayMatchesHandler().Handle(
            new ListThreeWayMatchesQuery(new PaginationParams(1, 20), null, null, ThreeWayMatch.Mismatch),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Total.Should().Be(1);
        result.Value!.Items.Single().InvoiceId.Should().Be(mismatched.Id);
    }

    [Fact]
    public async Task ListThreeWayMatches_FilterByInvoice_ReturnsOnlyThatInvoicesMatch()
    {
        var world = new World();
        var supplier = world.SeedSupplier();
        var (order, lines) = world.SeedSentOrder(supplier);
        var receipt = await world.PostGrnAsync(order, lines, 10m);
        var first = world.SeedSupplierInvoice(supplier, order, 990m, "INV-1");
        var second = world.SeedSupplierInvoice(supplier, order, 1000m, "INV-2");
        await world.MatchSupplierInvoiceHandler().Handle(
            new MatchSupplierInvoiceCommand(first.Id, new MatchSupplierInvoiceRequest(receipt.Id)),
            CancellationToken.None);
        await world.MatchSupplierInvoiceHandler().Handle(
            new MatchSupplierInvoiceCommand(second.Id, new MatchSupplierInvoiceRequest(receipt.Id)),
            CancellationToken.None);

        var result = await world.ListThreeWayMatchesHandler().Handle(
            new ListThreeWayMatchesQuery(new PaginationParams(1, 20), null, second.Id, null),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Total.Should().Be(1);
        result.Value!.Items.Single().InvoiceId.Should().Be(second.Id);
    }

    // -- World: one fake database + one handler per command/query ----------

    private sealed class World
    {
        public FakeDatabase Db { get; } = new();
        public Guid TenantId { get; } = Guid.NewGuid();
        public RecordingOutboxWriter Outbox { get; } = new();
        public FakeUnitOfWork Uow { get; } = new();

        public FakeSupplierRepository Suppliers { get; }
        public FakePurchaseOrderRepository Orders { get; }
        public FakePurchaseOrderLineRepository OrderLines { get; }
        public FakeGoodsReceiptRepository Receipts { get; }
        public FakeGoodsReceiptLineRepository ReceiptLines { get; }
        public FakeSupplierInvoiceRepository Invoices { get; }
        public FakeThreeWayMatchRepository Matches { get; }
        public FakeSupplierReturnRepository Returns { get; }

        public World()
        {
            Suppliers = new FakeSupplierRepository(Db.Suppliers);
            Orders = new FakePurchaseOrderRepository(Db.PurchaseOrders);
            OrderLines = new FakePurchaseOrderLineRepository(Db.PurchaseOrderLines);
            Receipts = new FakeGoodsReceiptRepository(Db.GoodsReceipts);
            ReceiptLines = new FakeGoodsReceiptLineRepository(Db.GoodsReceiptLines);
            Invoices = new FakeSupplierInvoiceRepository(Db.SupplierInvoices);
            Matches = new FakeThreeWayMatchRepository(Db.ThreeWayMatches);
            Returns = new FakeSupplierReturnRepository(Db.SupplierReturns);
        }

        public ITenantProvider Tenant => new FixedTenantProvider(TenantId);

        public CreateSupplierCommandHandler CreateSupplierHandler() =>
            new(Suppliers, Uow);

        public UpdateSupplierCommandHandler UpdateSupplierHandler() =>
            new(Suppliers, Uow);

        public DeactivateSupplierCommandHandler DeactivateSupplierHandler() =>
            new(Suppliers, Uow);

        public DeleteSupplierCommandHandler DeleteSupplierHandler() =>
            new(Suppliers, Orders, Uow);

        public CreatePurchaseOrderCommandHandler CreatePurchaseOrderHandler() =>
            new(Orders, OrderLines, Suppliers, Uow, Outbox, Tenant);

        public UpdatePurchaseOrderCommandHandler UpdatePurchaseOrderHandler() =>
            new(Orders, OrderLines, Uow);

        public ApprovePurchaseOrderCommandHandler ApprovePurchaseOrderHandler() =>
            new(Orders, OrderLines, Uow, Outbox, Tenant);

        public SubmitPurchaseOrderCommandHandler SubmitPurchaseOrderHandler() =>
            new(Orders, OrderLines, Uow);

        public CancelPurchaseOrderCommandHandler CancelPurchaseOrderHandler() =>
            new(Orders, OrderLines, Uow);

        public ClosePurchaseOrderCommandHandler ClosePurchaseOrderHandler() =>
            new(Orders, OrderLines, Uow);

        public CreateGoodsReceiptCommandHandler CreateGoodsReceiptHandler() =>
            new(Receipts, ReceiptLines, Orders, OrderLines, Uow);

        public UpdateGoodsReceiptCommandHandler UpdateGoodsReceiptHandler() =>
            new(Receipts, ReceiptLines, OrderLines, Uow);

        public SubmitGoodsReceiptForQcCommandHandler SubmitGoodsReceiptForQcHandler() =>
            new(Receipts, ReceiptLines, Uow);

        public RecordGoodsReceiptQcCommandHandler RecordGoodsReceiptQcHandler() =>
            new(Receipts, ReceiptLines, Uow);

        public PostGoodsReceiptCommandHandler PostGoodsReceiptHandler() =>
            new(Receipts, ReceiptLines, Orders, OrderLines, Uow, Outbox, Tenant);

        public RejectGoodsReceiptCommandHandler RejectGoodsReceiptHandler() =>
            new(Receipts, ReceiptLines, Uow);

        public CreateSupplierInvoiceCommandHandler CreateSupplierInvoiceHandler() =>
            new(Invoices, Suppliers, Orders, Uow);

        public MatchSupplierInvoiceCommandHandler MatchSupplierInvoiceHandler() =>
            new(Invoices, Receipts, ReceiptLines, OrderLines, Matches, Uow, Outbox, Tenant);

        public ApproveSupplierInvoiceCommandHandler ApproveSupplierInvoiceHandler() =>
            new(Invoices, Matches, Uow, Outbox, Tenant);

        public MarkSupplierInvoicePaidCommandHandler MarkSupplierInvoicePaidHandler() =>
            new(Invoices, Uow);

        public CreateSupplierReturnCommandHandler CreateSupplierReturnHandler() =>
            new(Returns, Receipts, ReceiptLines, Uow);

        public ApproveSupplierReturnCommandHandler ApproveSupplierReturnHandler() =>
            new(Returns, ReceiptLines, Uow);

        public CompleteSupplierReturnCommandHandler CompleteSupplierReturnHandler() =>
            new(Returns, Uow, Outbox, Tenant);

        public ResolveThreeWayMismatchCommandHandler ResolveThreeWayMismatchHandler() =>
            new(Matches, Uow);

        public GetSupplierByIdQueryHandler GetSupplierByIdHandler() => new(Suppliers);

        public ListSuppliersQueryHandler ListSuppliersHandler() => new(Suppliers);

        public GetPurchaseOrderByIdQueryHandler GetPurchaseOrderByIdHandler() =>
            new(Orders, OrderLines);

        public ListPurchaseOrdersQueryHandler ListPurchaseOrdersHandler() => new(Orders);

        public GetGoodsReceiptByIdQueryHandler GetGoodsReceiptByIdHandler() =>
            new(Receipts, ReceiptLines);

        public ListGoodsReceiptsQueryHandler ListGoodsReceiptsHandler() => new(Receipts);

        public GetSupplierInvoiceByIdQueryHandler GetSupplierInvoiceByIdHandler() => new(Invoices);

        public ListSupplierInvoicesQueryHandler ListSupplierInvoicesHandler() => new(Invoices);

        public GetSupplierReturnByIdQueryHandler GetSupplierReturnByIdHandler() => new(Returns);

        public ListSupplierReturnsQueryHandler ListSupplierReturnsHandler() => new(Returns);

        public GetThreeWayMatchByIdQueryHandler GetThreeWayMatchByIdHandler() => new(Matches);

        public ListThreeWayMatchesQueryHandler ListThreeWayMatchesHandler() => new(Matches);

        public Supplier SeedSupplier(string code = "SUP-1")
        {
            var supplier = Supplier.Create(code, $"Supplier {code}", null, null, "NET 30").Value!;
            Suppliers.Add(supplier);
            return supplier;
        }

        public (PurchaseOrder Order, IReadOnlyList<PurchaseOrderLine> Lines) SeedPurchaseOrder(
            Supplier supplier, string poNumber = "PO-2001", decimal qtyOrdered = 10m, decimal unitCost = 99m)
        {
            var order = PurchaseOrder.Create(poNumber, supplier.Id, Guid.NewGuid(),
                Today, null, null).Value!;
            var line = PurchaseOrderLine.Create(order.Id, Guid.NewGuid(), null, qtyOrdered, unitCost).Value!;
            order.RecalculateTotal(new[] { line });
            Orders.Add(order);
            OrderLines.Add(line);
            return (order, new[] { line });
        }

        public (PurchaseOrder Order, IReadOnlyList<PurchaseOrderLine> Lines) SeedSentOrder(
            Supplier supplier, string poNumber = "PO-2001", decimal qtyOrdered = 10m, decimal unitCost = 99m)
        {
            var (order, lines) = SeedPurchaseOrder(supplier, poNumber, qtyOrdered, unitCost);
            Ensure(order.Approve(Guid.NewGuid()));
            Ensure(order.Submit());
            return (order, lines);
        }

        public GoodsReceipt SeedGoodsReceipt(PurchaseOrder order, IReadOnlyList<PurchaseOrderLine> lines,
            decimal qtyReceived, decimal qtyAccepted, string grnNumber = "GRN-1001")
        {
            var receipt = GoodsReceipt.Create(grnNumber, order.Id, Guid.NewGuid(), Today, null).Value!;
            Receipts.Add(receipt);
            foreach (var poLine in lines)
            {
                var line = GoodsReceiptLine.Create(receipt.Id, poLine.Id, poLine.SkuId,
                    qtyReceived, qtyAccepted, null).Value!;
                ReceiptLines.Add(line);
            }

            return receipt;
        }

        /// <summary>
        /// Drives a receipt through the real handlers (create → QC → post) so
        /// the order lines and order status move exactly as production moves
        /// them. Throws when any step fails — a seed failure is a test bug.
        /// </summary>
        public async Task<GoodsReceipt> PostGrnAsync(PurchaseOrder order,
            IReadOnlyList<PurchaseOrderLine> lines, decimal acceptedQty, string grnNumber = "GRN-1001")
        {
            var receipt = SeedGoodsReceipt(order, lines, acceptedQty, acceptedQty, grnNumber);
            Ensure(receipt.SubmitForQc());
            foreach (var line in Db.GoodsReceiptLines.Where(l => l.GrnId == receipt.Id).ToList())
            {
                var qc = await RecordGoodsReceiptQcHandler().Handle(
                    new RecordGoodsReceiptQcCommand(receipt.Id, line.Id, true), CancellationToken.None);
                Ensure(qc);
            }

            var posted = await PostGoodsReceiptHandler().Handle(
                new PostGoodsReceiptCommand(receipt.Id), CancellationToken.None);
            Ensure(posted);
            return receipt;
        }

        public SupplierInvoice SeedSupplierInvoice(Supplier supplier, PurchaseOrder? order,
            decimal amount, string invoiceNumber = "INV-SUP-1")
        {
            var invoice = SupplierInvoice.Create(invoiceNumber, supplier.Id, order?.Id,
                Today, amount, 0m).Value!;
            Invoices.Add(invoice);
            return invoice;
        }

        public SupplierReturn SeedSupplierReturn(GoodsReceipt receipt, Guid skuId, decimal qty,
            string reasonCode = "DAMAGED")
        {
            var supplierReturn = SupplierReturn.Create(receipt.Id, receipt.StoreId, skuId, qty, reasonCode).Value!;
            Returns.Add(supplierReturn);
            return supplierReturn;
        }

        private static void Ensure(Anaya.Shared.Kernel.Result result)
        {
            if (result.IsFailure)
            {
                throw new InvalidOperationException(
                    $"Test seed failed: {result.Error!.Code} — {result.Error.Message}");
            }
        }

        private static void Ensure<T>(Anaya.Shared.Kernel.Result<T> result)
        {
            if (result.IsFailure)
            {
                throw new InvalidOperationException(
                    $"Test seed failed: {result.Error!.Code} — {result.Error.Message}");
            }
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
    public List<Supplier> Suppliers { get; } = new();
    public List<PurchaseOrder> PurchaseOrders { get; } = new();
    public List<PurchaseOrderLine> PurchaseOrderLines { get; } = new();
    public List<GoodsReceipt> GoodsReceipts { get; } = new();
    public List<GoodsReceiptLine> GoodsReceiptLines { get; } = new();
    public List<SupplierInvoice> SupplierInvoices { get; } = new();
    public List<ThreeWayMatch> ThreeWayMatches { get; } = new();
    public List<SupplierReturn> SupplierReturns { get; } = new();
}

/// <summary>
/// Generic in-memory stand-in for <see cref="IRepository{T}"/>.
/// Mirrors the EF behaviour the handlers rely on: Add assigns a Guid id when
/// the entity has none yet (EF Core generates Guid keys on Add), ListAsync
/// filters, orders deterministically (CreatedAt, then Id) and pages.
/// TenantId is NOT stamped here — the DbContext owns stamping in production.
/// </summary>
internal class InMemoryRepository<T> : IRepository<T> where T : class
{
    private readonly List<T> _store;

    public InMemoryRepository() : this(new List<T>())
    {
    }

    public InMemoryRepository(List<T> store)
    {
        _store = store;
    }

    public IReadOnlyList<T> Items => _store;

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

        _store.Add(entity);
    }

    public void Remove(T entity)
    {
        _store.Remove(entity);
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
internal sealed class FakeSupplierRepository : InMemoryRepository<Supplier>, ISupplierRepository
{
    public FakeSupplierRepository(List<Supplier> store) : base(store)
    {
    }
}

internal sealed class FakePurchaseOrderRepository : InMemoryRepository<PurchaseOrder>, IPurchaseOrderRepository
{
    public FakePurchaseOrderRepository(List<PurchaseOrder> store) : base(store)
    {
    }
}

internal sealed class FakePurchaseOrderLineRepository : InMemoryRepository<PurchaseOrderLine>, IPurchaseOrderLineRepository
{
    public FakePurchaseOrderLineRepository(List<PurchaseOrderLine> store) : base(store)
    {
    }
}

internal sealed class FakeGoodsReceiptRepository : InMemoryRepository<GoodsReceipt>, IGoodsReceiptRepository
{
    public FakeGoodsReceiptRepository(List<GoodsReceipt> store) : base(store)
    {
    }
}

internal sealed class FakeGoodsReceiptLineRepository : InMemoryRepository<GoodsReceiptLine>, IGoodsReceiptLineRepository
{
    public FakeGoodsReceiptLineRepository(List<GoodsReceiptLine> store) : base(store)
    {
    }
}

internal sealed class FakeSupplierInvoiceRepository : InMemoryRepository<SupplierInvoice>, ISupplierInvoiceRepository
{
    public FakeSupplierInvoiceRepository(List<SupplierInvoice> store) : base(store)
    {
    }
}

internal sealed class FakeThreeWayMatchRepository : InMemoryRepository<ThreeWayMatch>, IThreeWayMatchRepository
{
    public FakeThreeWayMatchRepository(List<ThreeWayMatch> store) : base(store)
    {
    }
}

internal sealed class FakeSupplierReturnRepository : InMemoryRepository<SupplierReturn>, ISupplierReturnRepository
{
    public FakeSupplierReturnRepository(List<SupplierReturn> store) : base(store)
    {
    }
}

internal sealed class FakeUnitOfWork : IUnitOfWork
{
    public int SaveChangesCalls { get; private set; }

    public Task<int> SaveChangesAsync(CancellationToken ct = default)
    {
        SaveChangesCalls++;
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
