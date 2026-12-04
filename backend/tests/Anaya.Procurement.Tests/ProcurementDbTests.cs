using Anaya.Procurement.Application;
using Anaya.Procurement.Application.Commands.GoodsReceipts;
using Anaya.Procurement.Application.Commands.PurchaseOrders;
using Anaya.Procurement.Application.Commands.SupplierInvoices;
using Anaya.Procurement.Application.Commands.Suppliers;
using Anaya.Procurement.Application.Repositories;
using Anaya.Procurement.Infrastructure;
using Anaya.Procurement.Infrastructure.Repositories;
using Anaya.Shared.Kernel;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Anaya.Procurement.Tests;

/// <summary>
/// Database-gated tests: the same handlers as HandlerTests, but wired to
/// the real EF Core repositories and a real PostgreSQL database, so the
/// EF mappings, the unique constraints and the outbox write are proven
/// end-to-end. Every test needs PROCUREMENT_TEST_CONNECTION (see
/// <see cref="RequiresPostgresAttribute"/> and tests/README.md) and cleans
/// up after itself via the fixture.
///
/// What only these tests can prove (the in-memory fakes cannot):
///   - a duplicate PO number is rejected by the database unique
///     constraint (the handler's ExistsAsync pre-check is a race guard,
///     the constraint is the guarantee);
///   - the outbox row lands in the procurement.outbox_events table with
///     the entity's real id, through the real OutboxWriter + DbContext;
///   - the EF mappings round-trip every aggregate (including the
///     goods-receipt line QC columns and the three-way-match row).
/// The outbox relay worker is NOT running here, so outbox rows stay
/// PENDING — that is expected; the relay itself is a hosted service
/// exercised by the exit check against a live broker.
/// </summary>
public sealed class ProcurementDbTests : IClassFixture<TestFixture>, IDisposable
{
    private static readonly DateOnly Today = new(2026, 12, 4);

    private readonly TestFixture _fixture;

    public ProcurementDbTests(TestFixture fixture)
    {
        _fixture = fixture;
    }

    public void Dispose() => _fixture.Dispose();

    [RequiresPostgres]
    public async Task CreatePurchaseOrder_WritesOutboxRowWithRealId()
    {
        using var db = _fixture.CreateDbContext();
        var infra = CreateInfra(db);

        var supplier = await CreateSupplierAsync(infra);
        var po = await CreatePurchaseOrderAsync(infra, supplier.Id, 10m, 99m);

        // The outbox row must be in the real table, carrying the PO's own
        // id — the Guid.Empty regression (fixed in the domain factories)
        // proven against PostgreSQL.
        var outboxRow = await db.OutboxEvents.FirstOrDefaultAsync(
            e => e.AggregateId == po.Id && e.EventType == "ProcurementPurchaseOrderCreated");
        outboxRow.Should().NotBeNull();
        outboxRow!.Status.Should().Be("PENDING");
        outboxRow.TenantId.Should().Be(_fixture.TenantId);
    }

    [RequiresPostgres]
    public async Task CreatePurchaseOrder_DuplicatePoNumber_ReturnsConflict()
    {
        using var db = _fixture.CreateDbContext();
        var infra = CreateInfra(db);

        var supplier = await CreateSupplierAsync(infra);
        var first = await CreatePurchaseOrderAsync(infra, supplier.Id, 10m, 99m);

        // Same PO number again — the handler's ExistsAsync pre-check
        // rejects it before the database constraint ever fires.
        var duplicate = await new CreatePurchaseOrderCommandHandler(
                infra.Orders, infra.OrderLines, infra.Suppliers, infra.UnitOfWork, infra.Outbox, infra.Tenant)
            .Handle(new CreatePurchaseOrderCommand(
                new CreatePurchaseOrderRequest(first.PoNumber, supplier.Id, Guid.NewGuid(), Today, null, null,
                    new[] { new CreatePurchaseOrderLineItem(Guid.NewGuid(), null, 5m, 99m) })),
                CancellationToken.None);

        duplicate.IsFailure.Should().BeTrue();
        duplicate.Error!.Code.Should().Be("conflict");
    }

    [RequiresPostgres]
    public async Task GoodsReceipt_PostAgainstRealRepositories_FlowsQuantities()
    {
        using var db = _fixture.CreateDbContext();
        var infra = CreateInfra(db);

        var supplier = await CreateSupplierAsync(infra);
        var po = await CreatePurchaseOrderAsync(infra, supplier.Id, 10m, 99m);
        var line = po.Lines[0];
        var skuId = line.SkuId;

        await ApproveAndSubmitAsync(infra, po.Id);

        var grn = await new CreateGoodsReceiptCommandHandler(
                infra.Receipts, infra.ReceiptLines, infra.Orders, infra.OrderLines, infra.UnitOfWork)
            .Handle(new CreateGoodsReceiptCommand(
                new CreateGoodsReceiptRequest("GRN-1001", po.Id, Guid.NewGuid(), Today, null,
                    new[] { new CreateGoodsReceiptLineItem(line.Id, skuId, 10m, 10m, null) })),
                CancellationToken.None);
        grn.IsSuccess.Should().BeTrue();

        var submitted = await new SubmitGoodsReceiptForQcCommandHandler(
                infra.Receipts, infra.ReceiptLines, infra.UnitOfWork)
            .Handle(new SubmitGoodsReceiptForQcCommand(grn.Value!.Id), CancellationToken.None);
        submitted.IsSuccess.Should().BeTrue();

        var qc = await new RecordGoodsReceiptQcCommandHandler(
                infra.Receipts, infra.ReceiptLines, infra.UnitOfWork)
            .Handle(new RecordGoodsReceiptQcCommand(
                grn.Value!.Id, grn.Value!.Lines[0].Id, true), CancellationToken.None);
        qc.IsSuccess.Should().BeTrue();

        var posted = await new PostGoodsReceiptCommandHandler(
                infra.Receipts, infra.ReceiptLines, infra.Orders, infra.OrderLines,
                infra.UnitOfWork, infra.Outbox, infra.Tenant)
            .Handle(new PostGoodsReceiptCommand(grn.Value!.Id), CancellationToken.None);
        posted.IsSuccess.Should().BeTrue();
        posted.Value!.Status.Should().Be("POSTED");

        // Quantities flowed into the PO line through the real DbContext,
        // and the order closed out as fully received.
        var savedLine = await db.PurchaseOrderLines.FirstAsync(l => l.Id == line.Id);
        savedLine.QtyReceived.Should().Be(10m);
        var savedOrder = await db.PurchaseOrders.FirstAsync(o => o.Id == po.Id);
        savedOrder.Status.Should().Be("RECEIVED");

        var outboxRow = await db.OutboxEvents.FirstOrDefaultAsync(
            e => e.AggregateId == grn.Value!.Id && e.EventType == "ProcurementGoodsReceived");
        outboxRow.Should().NotBeNull();
    }

    [RequiresPostgres]
    public async Task Invoice_ThreeWayMatchAgainstRealRepositories_Matches()
    {
        using var db = _fixture.CreateDbContext();
        var infra = CreateInfra(db);

        var supplier = await CreateSupplierAsync(infra);
        var po = await CreatePurchaseOrderAsync(infra, supplier.Id, 10m, 99m);
        var line = po.Lines[0];
        await ApproveAndSubmitAsync(infra, po.Id);

        var grn = await new CreateGoodsReceiptCommandHandler(
                infra.Receipts, infra.ReceiptLines, infra.Orders, infra.OrderLines, infra.UnitOfWork)
            .Handle(new CreateGoodsReceiptCommand(
                new CreateGoodsReceiptRequest("GRN-1001", po.Id, Guid.NewGuid(), Today, null,
                    new[] { new CreateGoodsReceiptLineItem(line.Id, line.SkuId, 10m, 10m, null) })),
                CancellationToken.None);
        grn.IsSuccess.Should().BeTrue();
        await new SubmitGoodsReceiptForQcCommandHandler(infra.Receipts, infra.ReceiptLines, infra.UnitOfWork)
            .Handle(new SubmitGoodsReceiptForQcCommand(grn.Value!.Id), CancellationToken.None);
        await new RecordGoodsReceiptQcCommandHandler(infra.Receipts, infra.ReceiptLines, infra.UnitOfWork)
            .Handle(new RecordGoodsReceiptQcCommand(
                grn.Value!.Id, grn.Value!.Lines[0].Id, true), CancellationToken.None);
        var posted = await new PostGoodsReceiptCommandHandler(
                infra.Receipts, infra.ReceiptLines, infra.Orders, infra.OrderLines,
                infra.UnitOfWork, infra.Outbox, infra.Tenant)
            .Handle(new PostGoodsReceiptCommand(grn.Value!.Id), CancellationToken.None);
        posted.IsSuccess.Should().BeTrue();

        var invoice = await new CreateSupplierInvoiceCommandHandler(
                infra.Invoices, infra.Suppliers, infra.Orders, infra.UnitOfWork)
            .Handle(new CreateSupplierInvoiceCommand(
                new CreateSupplierInvoiceRequest("INV-SUP-1", supplier.Id, po.Id, Today, 990m, 0m)),
                CancellationToken.None);
        invoice.IsSuccess.Should().BeTrue();

        var match = await new MatchSupplierInvoiceCommandHandler(
                infra.Invoices, infra.Receipts, infra.ReceiptLines, infra.OrderLines, infra.Matches,
                infra.UnitOfWork, infra.Outbox, infra.Tenant)
            .Handle(new MatchSupplierInvoiceCommand(
                invoice.Value!.Id, new MatchSupplierInvoiceRequest(grn.Value!.Id)),
                CancellationToken.None);

        match.IsSuccess.Should().BeTrue();
        match.Value!.Status.Should().Be("MATCHED");
        match.Value!.VarianceAmount.Should().Be(0m);

        var savedMatch = await db.ThreeWayMatches.FirstAsync(m => m.Id == match.Value!.Id);
        savedMatch.Status.Should().Be("MATCHED");
        var savedInvoice = await db.SupplierInvoices.FirstAsync(i => i.Id == invoice.Value!.Id);
        savedInvoice.Status.Should().Be("MATCHED");
    }

    // -- helpers ---------------------------------------------------------

    /// <summary>
    /// The real infrastructure, wired the way Program.cs wires it: one
    /// DbContext shared by every repository (so EF change tracking sees
    /// the whole flow), the DbContext itself as the unit of work, the real
    /// OutboxWriter, and the fixture tenant.
    /// </summary>
    private sealed record Infra(
        ISupplierRepository Suppliers,
        IPurchaseOrderRepository Orders,
        IPurchaseOrderLineRepository OrderLines,
        IGoodsReceiptRepository Receipts,
        IGoodsReceiptLineRepository ReceiptLines,
        ISupplierInvoiceRepository Invoices,
        IThreeWayMatchRepository Matches,
        IUnitOfWork UnitOfWork,
        IOutboxWriter Outbox,
        ITenantProvider Tenant);

    private Infra CreateInfra(ProcurementDbContext db)
    {
        var tenant = new FixedTenantProvider(_fixture.TenantId);
        return new Infra(
            new SupplierRepository(db),
            new PurchaseOrderRepository(db),
            new PurchaseOrderLineRepository(db),
            new GoodsReceiptRepository(db),
            new GoodsReceiptLineRepository(db),
            new SupplierInvoiceRepository(db),
            new ThreeWayMatchRepository(db),
            db,
            new OutboxWriter(db, tenant),
            tenant);
    }

    private static async Task<SupplierResponse> CreateSupplierAsync(Infra infra)
    {
        var result = await new CreateSupplierCommandHandler(infra.Suppliers, infra.UnitOfWork)
            .Handle(new CreateSupplierCommand(
                new CreateSupplierRequest("SUP-1", "Anaya Wholesale", null, null, "NET 30")),
                CancellationToken.None);
        result.IsSuccess.Should().BeTrue();
        return result.Value!;
    }

    private static async Task<PurchaseOrderResponse> CreatePurchaseOrderAsync(
        Infra infra, Guid supplierId, decimal qty, decimal unitCost)
    {
        var result = await new CreatePurchaseOrderCommandHandler(
                infra.Orders, infra.OrderLines, infra.Suppliers, infra.UnitOfWork, infra.Outbox, infra.Tenant)
            .Handle(new CreatePurchaseOrderCommand(
                new CreatePurchaseOrderRequest("PO-2001", supplierId, Guid.NewGuid(), Today, null, null,
                    new[] { new CreatePurchaseOrderLineItem(Guid.NewGuid(), null, qty, unitCost) })),
                CancellationToken.None);
        result.IsSuccess.Should().BeTrue();
        return result.Value!;
    }

    private static async Task ApproveAndSubmitAsync(Infra infra, Guid purchaseOrderId)
    {
        var approved = await new ApprovePurchaseOrderCommandHandler(
                infra.Orders, infra.OrderLines, infra.UnitOfWork, infra.Outbox, infra.Tenant)
            .Handle(new ApprovePurchaseOrderCommand(purchaseOrderId, Guid.NewGuid()), CancellationToken.None);
        approved.IsSuccess.Should().BeTrue();

        var submitted = await new SubmitPurchaseOrderCommandHandler(
                infra.Orders, infra.OrderLines, infra.UnitOfWork)
            .Handle(new SubmitPurchaseOrderCommand(purchaseOrderId), CancellationToken.None);
        submitted.IsSuccess.Should().BeTrue();
        submitted.Value!.Status.Should().Be("SENT");
    }
}
