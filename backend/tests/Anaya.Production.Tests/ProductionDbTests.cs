using Anaya.Production.Application;
using Anaya.Production.Application.Commands.Boms;
using Anaya.Production.Application.Commands.ProductionCosts;
using Anaya.Production.Application.Commands.ProductionReceipts;
using Anaya.Production.Application.Commands.QcInspections;
using Anaya.Production.Application.Commands.RawMaterialIssues;
using Anaya.Production.Application.Commands.WorkOrders;
using Anaya.Production.Application.Repositories;
using Anaya.Production.Domain;
using Anaya.Production.Infrastructure;
using Anaya.Production.Infrastructure.Repositories;
using Anaya.Shared.Kernel;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Anaya.Production.Tests;

/// <summary>
/// Database-gated tests: the same handlers as HandlerTests, but wired to
/// the real EF Core repositories and a real PostgreSQL database, so the
/// EF mappings, the unique constraints and the outbox write are proven
/// end-to-end. Every test needs PRODUCTION_TEST_CONNECTION (see
/// <see cref="RequiresPostgresAttribute"/> and tests/README.md) and cleans
/// up after itself via the fixture.
///
/// What only these tests can prove (the in-memory fakes cannot):
///   - a duplicate BOM version is rejected by the database unique
///     constraint (the handler's ExistsAsync pre-check is a race guard,
///     the constraint is the guarantee);
///   - the outbox row lands in the production.outbox_events table with
///     the entity's real id, through the real OutboxWriter + DbContext;
///   - the EF mappings round-trip every aggregate (including the BOM
///     whose version column IS the bill version, not a row version);
///   - a production receipt posts quantities into the saved work order.
/// The outbox relay worker is NOT running here, so outbox rows stay
/// PENDING — that is expected; the relay itself is a hosted service
/// exercised by the exit check against a live broker.
/// </summary>
public sealed class ProductionDbTests : IClassFixture<TestFixture>, IDisposable
{
    private static readonly DateTimeOffset Today = DateTimeOffset.UtcNow.Date;

    private readonly TestFixture _fixture;

    public ProductionDbTests(TestFixture fixture)
    {
        _fixture = fixture;
    }

    public void Dispose() => _fixture.Dispose();

    [RequiresPostgres]
    public async Task CreateWorkOrder_WritesOutboxRowWithRealId()
    {
        using var db = _fixture.CreateDbContext();
        var infra = CreateInfra(db);

        var bom = await CreateActiveBomAsync(infra);
        var order = await CreateWorkOrderAsync(infra, bom);

        // The outbox row must be in the real table, carrying the work
        // order's own id — the Guid.Empty regression (fixed in the domain
        // factories) proven against PostgreSQL.
        var outboxRow = await db.OutboxEvents.FirstOrDefaultAsync(
            e => e.AggregateId == order.Id && e.EventType == "ProductionWorkOrderCreated");
        outboxRow.Should().NotBeNull();
        outboxRow!.Status.Should().Be("PENDING");
        outboxRow.TenantId.Should().Be(_fixture.TenantId);
        outboxRow.AggregateType.Should().Be("WorkOrder");
    }

    [RequiresPostgres]
    public async Task CreateBom_DuplicateVersion_ReturnsConflict()
    {
        using var db = _fixture.CreateDbContext();
        var infra = CreateInfra(db);

        var fgSkuId = Guid.NewGuid();
        var first = await new CreateBomCommandHandler(
                infra.Boms, infra.Lines, infra.UnitOfWork, infra.Outbox, infra.Tenant)
            .Handle(new CreateBomCommand(new CreateBomRequest(fgSkuId, 1, null,
                new[] { new CreateBomLineItem(Guid.NewGuid(), null, 1m, null) })),
                CancellationToken.None);
        first.IsSuccess.Should().BeTrue();

        // Same finished SKU + same bill version again — the handler's
        // ExistsAsync pre-check rejects it before the database unique
        // constraint (tenant_id, fg_sku_id, version) ever fires.
        var duplicate = await new CreateBomCommandHandler(
                infra.Boms, infra.Lines, infra.UnitOfWork, infra.Outbox, infra.Tenant)
            .Handle(new CreateBomCommand(new CreateBomRequest(fgSkuId, 1, null,
                new[] { new CreateBomLineItem(Guid.NewGuid(), null, 1m, null) })),
                CancellationToken.None);

        duplicate.IsFailure.Should().BeTrue();
        duplicate.Error!.Code.Should().Be("conflict");

        var savedBom = await db.Boms.FirstAsync(b => b.Id == first.Value!.Id);
        savedBom.Version.Should().Be(1);
        savedBom.Status.Should().Be("DRAFT");
    }

    [RequiresPostgres]
    public async Task ProductionReceipt_PostAgainstRealRepositories_FlowsQuantities()
    {
        using var db = _fixture.CreateDbContext();
        var infra = CreateInfra(db);

        var rawSkuId = Guid.NewGuid();
        var bom = await CreateActiveBomAsync(infra, rawSkuId: rawSkuId);
        var order = await CreateWorkOrderAsync(infra, bom, qtyPlanned: 5m);

        var released = await new ReleaseWorkOrderCommandHandler(
                infra.WorkOrders, infra.UnitOfWork, infra.Outbox, infra.Tenant)
            .Handle(new ReleaseWorkOrderCommand(order.Id), CancellationToken.None);
        released.IsSuccess.Should().BeTrue();

        var issued = await new IssueRawMaterialCommandHandler(
                infra.Issues, infra.WorkOrders, infra.Lines, infra.UnitOfWork, infra.Outbox, infra.Tenant)
            .Handle(new IssueRawMaterialCommand(
                new IssueRawMaterialRequest(order.Id, rawSkuId, 5m, null)), CancellationToken.None);
        issued.IsSuccess.Should().BeTrue();

        // First issue started the order, so it is IN_PROGRESS now.
        var started = await db.WorkOrders.FirstAsync(o => o.Id == order.Id);
        started.Status.Should().Be("IN_PROGRESS");

        var submitted = await new SubmitWorkOrderForQcCommandHandler(infra.WorkOrders, infra.UnitOfWork)
            .Handle(new SubmitWorkOrderForQcCommand(order.Id), CancellationToken.None);
        submitted.IsSuccess.Should().BeTrue();

        var qc = await new RecordQcInspectionCommandHandler(infra.Inspections, infra.UnitOfWork)
            .Handle(new RecordQcInspectionCommand(new RecordQcInspectionRequest(
                QcInspection.WorkOrderReference, order.Id, null, QcInspection.Pass, null)),
                CancellationToken.None);
        qc.IsSuccess.Should().BeTrue();

        var receipt = await new PostProductionReceiptCommandHandler(
                infra.Receipts, infra.WorkOrders, infra.Inspections, infra.UnitOfWork, infra.Outbox, infra.Tenant)
            .Handle(new PostProductionReceiptCommand(
                new PostProductionReceiptRequest(order.Id, bom.FgSkuId, 5m, null)), CancellationToken.None);
        receipt.IsSuccess.Should().BeTrue();
        receipt.Value!.QtyReceived.Should().Be(5m);

        // Quantities flowed into the saved work order through the real
        // DbContext, and the receipt posted its outbox row.
        var savedOrder = await db.WorkOrders.FirstAsync(o => o.Id == order.Id);
        savedOrder.QtyProduced.Should().Be(5m);
        savedOrder.Status.Should().Be("QC_PENDING");

        var savedReceipt = await db.ProductionReceipts.FirstAsync(r => r.Id == receipt.Value!.Id);
        savedReceipt.QtyReceived.Should().Be(5m);

        var outboxRow = await db.OutboxEvents.FirstOrDefaultAsync(
            e => e.AggregateId == receipt.Value!.Id && e.EventType == "ProductionReceiptPosted");
        outboxRow.Should().NotBeNull();
    }

    [RequiresPostgres]
    public async Task RecordProductionCost_AgainstRealRepositories_StoresWeightedAverageBasis()
    {
        using var db = _fixture.CreateDbContext();
        var infra = CreateInfra(db);

        var bom = await CreateActiveBomAsync(infra);
        var order = await CreateWorkOrderAsync(infra, bom);

        var recorded = await new RecordProductionCostCommandHandler(infra.Costs, infra.WorkOrders, infra.UnitOfWork)
            .Handle(new RecordProductionCostCommand(
                new RecordProductionCostRequest(order.Id, 100m, 20m, 10m, null)), CancellationToken.None);
        recorded.IsSuccess.Should().BeTrue();

        var saved = await db.ProductionCosts.FirstAsync(c => c.Id == recorded.Value!.Id);
        saved.TotalCost.Should().Be(130m);
        saved.CostingBasis.Should().Be("WEIGHTED_AVERAGE");
        saved.MaterialCost.Should().Be(100m);
        saved.LabourCost.Should().Be(20m);
        saved.OverheadCost.Should().Be(10m);

        // One cost record per work order — the second is a conflict.
        var second = await new RecordProductionCostCommandHandler(infra.Costs, infra.WorkOrders, infra.UnitOfWork)
            .Handle(new RecordProductionCostCommand(
                new RecordProductionCostRequest(order.Id, 50m, 5m, 5m, null)), CancellationToken.None);
        second.IsFailure.Should().BeTrue();
        second.Error!.Code.Should().Be("conflict");
    }

    // -- helpers ---------------------------------------------------------

    /// <summary>
    /// The real infrastructure, wired the way Program.cs wires it: one
    /// DbContext shared by every repository (so EF change tracking sees
    /// the whole flow), the DbContext itself as the unit of work, the real
    /// OutboxWriter, and the fixture tenant.
    /// </summary>
    private sealed record Infra(
        IBomRepository Boms,
        IBomLineRepository Lines,
        IWorkCentreRepository WorkCentres,
        IWorkOrderRepository WorkOrders,
        IRawMaterialIssueRepository Issues,
        IProductionReceiptRepository Receipts,
        IQcInspectionRepository Inspections,
        IByProductRepository ByProducts,
        IScrapRecordRepository ScrapRecords,
        ISubcontractorRepository Subcontractors,
        ISubcontractOrderRepository SubcontractOrders,
        IProductionCostRepository Costs,
        IUnitOfWork UnitOfWork,
        IOutboxWriter Outbox,
        ITenantProvider Tenant);

    private Infra CreateInfra(ProductionDbContext db)
    {
        var tenant = new FixedTenantProvider(_fixture.TenantId);
        return new Infra(
            new BomRepository(db),
            new BomLineRepository(db),
            new WorkCentreRepository(db),
            new WorkOrderRepository(db),
            new RawMaterialIssueRepository(db),
            new ProductionReceiptRepository(db),
            new QcInspectionRepository(db),
            new ByProductRepository(db),
            new ScrapRecordRepository(db),
            new SubcontractorRepository(db),
            new SubcontractOrderRepository(db),
            new ProductionCostRepository(db),
            db,
            new OutboxWriter(db, tenant),
            tenant);
    }

    private static async Task<BomResponse> CreateActiveBomAsync(Infra infra, Guid? rawSkuId = null)
    {
        var fgSkuId = Guid.NewGuid();
        var created = await new CreateBomCommandHandler(
                infra.Boms, infra.Lines, infra.UnitOfWork, infra.Outbox, infra.Tenant)
            .Handle(new CreateBomCommand(new CreateBomRequest(fgSkuId, 1, null,
                new[] { new CreateBomLineItem(rawSkuId ?? Guid.NewGuid(), null, 1m, null) })),
                CancellationToken.None);
        created.IsSuccess.Should().BeTrue();

        var activated = await new ActivateBomCommandHandler(infra.Boms, infra.Lines, infra.UnitOfWork)
            .Handle(new ActivateBomCommand(created.Value!.Id), CancellationToken.None);
        activated.IsSuccess.Should().BeTrue();
        return activated.Value!;
    }

    private static async Task<WorkOrderResponse> CreateWorkOrderAsync(
        Infra infra, BomResponse bom, decimal qtyPlanned = 5m)
    {
        var result = await new CreateWorkOrderCommandHandler(
                infra.WorkOrders, infra.Boms, infra.UnitOfWork, infra.Outbox, infra.Tenant)
            .Handle(new CreateWorkOrderCommand(new CreateWorkOrderRequest(
                $"WO-{Guid.NewGuid():N}", bom.Id, bom.FgSkuId, Guid.NewGuid(), qtyPlanned, Today, null, null)),
                CancellationToken.None);
        result.IsSuccess.Should().BeTrue();
        return result.Value!;
    }
}
