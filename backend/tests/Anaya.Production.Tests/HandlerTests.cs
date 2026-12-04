using System.Linq.Expressions;
using Anaya.Production.Application;
using Anaya.Production.Application.Commands.Boms;
using Anaya.Production.Application.Commands.ByProducts;
using Anaya.Production.Application.Commands.ProductionCosts;
using Anaya.Production.Application.Commands.ProductionReceipts;
using Anaya.Production.Application.Commands.QcInspections;
using Anaya.Production.Application.Commands.RawMaterialIssues;
using Anaya.Production.Application.Commands.ScrapRecords;
using Anaya.Production.Application.Commands.SubcontractOrders;
using Anaya.Production.Application.Commands.Subcontractors;
using Anaya.Production.Application.Commands.WorkCentres;
using Anaya.Production.Application.Commands.WorkOrders;
using Anaya.Production.Application.Queries.Boms;
using Anaya.Production.Application.Queries.ByProducts;
using Anaya.Production.Application.Queries.ProductionCosts;
using Anaya.Production.Application.Queries.ProductionReceipts;
using Anaya.Production.Application.Queries.QcInspections;
using Anaya.Production.Application.Queries.RawMaterialIssues;
using Anaya.Production.Application.Queries.ScrapRecords;
using Anaya.Production.Application.Queries.SubcontractOrders;
using Anaya.Production.Application.Queries.Subcontractors;
using Anaya.Production.Application.Queries.WorkCentres;
using Anaya.Production.Application.Queries.WorkOrders;
using Anaya.Production.Application.Repositories;
using Anaya.Production.Domain;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentAssertions;
using Xunit;

namespace Anaya.Production.Tests;

/// <summary>
/// Handler tests for the Production service, against hand-written in-memory
/// fake repositories — no Moq, no database. The ValidationBehavior pipeline
/// is NOT exercised here (see ValidatorTests); these tests prove handler
/// logic: state guards, duplicate/conflict rules, over-issue and
/// over-receipt caps, and that every outbox write forwards the entity's
/// real id (the Catalog v1 Guid.Empty bug must not recur).
///
/// VERIFIED handler surface (read from Anaya.Production.Application on
/// 2026-12-04 — commands wrap *Request records; handlers take aggregate
/// repository interfaces, never DbSets):
///   Commands (31): CreateBom, AddBomLine, RemoveBomLine, ActivateBom,
///     ArchiveBom; CreateWorkCentre, UpdateWorkCentre, DeleteWorkCentre;
///     CreateWorkOrder, ReleaseWorkOrder, StartWorkOrder,
///     SubmitWorkOrderForQc, CompleteWorkOrder, CloseWorkOrder,
///     CancelWorkOrder; IssueRawMaterial; PostProductionReceipt;
///     RecordQcInspection; RecordByProduct; RecordScrap;
///     CreateSubcontractor, ActivateSubcontractor, DeactivateSubcontractor,
///     DeleteSubcontractor; CreateSubcontractOrder, SendSubcontractOrder,
///     MarkSubcontractOrderReceived, CloseSubcontractOrder,
///     CancelSubcontractOrder; RecordProductionCost, UpdateProductionCost.
///   Queries (26): GetBomById, ListBoms, ListBomLines, GetActiveBomForSku;
///     GetWorkCentreById, ListWorkCentres; GetWorkOrderById,
///     ListWorkOrders; GetRawMaterialIssueById, ListRawMaterialIssues;
///     GetProductionReceiptById, ListProductionReceipts;
///     GetByProductById, ListByProducts; GetQcInspectionById,
///     ListQcInspections; GetScrapRecordById, ListScrapRecords;
///     GetProductionCostByWorkOrder, ListProductionCosts;
///     GetSubcontractOrderById, ListSubcontractOrders;
///     GetSubcontractorById, ListSubcontractors.
///   Outbox events (6, Shared.Contracts): ProductionBomCreated ("Bom"),
///     ProductionWorkOrderCreated / ProductionWorkOrderReleased /
///     ProductionWorkOrderCompleted ("WorkOrder"),
///     ProductionRawMaterialIssued ("RawMaterialIssue"),
///     ProductionReceiptPosted ("ProductionReceipt"). All other commands
///     are silent — no outbox row.
/// </summary>
public sealed class HandlerTests
{
    private static readonly DateTimeOffset Today = DateTimeOffset.UtcNow.Date;

    // ------------------------------------------------------------------
    // BOM commands.
    // ------------------------------------------------------------------

    [Fact]
    public async Task CreateBom_Succeeds_ReturnsBomWithLines_AndOutboxCarriesBomId()
    {
        var world = new World();
        var fgSkuId = Guid.NewGuid();
        var rawSkuId = Guid.NewGuid();

        var result = await world.CreateBomHandler().Handle(
            new CreateBomCommand(new CreateBomRequest(fgSkuId, 1, null,
                new[] { new CreateBomLineItem(rawSkuId, null, 1m, 5m) })),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.FgSkuId.Should().Be(fgSkuId);
        result.Value.Version.Should().Be(1);
        result.Value.Status.Should().Be(Bom.Draft);
        result.Value.Lines.Should().HaveCount(1);
        result.Value.Lines[0].RawSkuId.Should().Be(rawSkuId);

        world.Outbox.Written.Should().ContainSingle();
        var (aggregateType, aggregateId, eventType, payload) = world.Outbox.Written[0];
        aggregateType.Should().Be("Bom");
        aggregateId.Should().Be(result.Value.Id);
        eventType.Should().Be(nameof(ProductionBomCreated));
        payload.Should().BeOfType<ProductionBomCreated>();
        ((ProductionBomCreated)payload).BomId.Should().Be(result.Value.Id);
        ((ProductionBomCreated)payload).FgSkuId.Should().Be(fgSkuId);
        world.Uow.SaveChangesCalls.Should().Be(1);
    }

    [Fact]
    public async Task CreateBom_DuplicateVersionForSameSku_ReturnsConflict()
    {
        var world = new World();
        var fgSkuId = Guid.NewGuid();
        world.SeedBom(fgSkuId, version: 1);

        var result = await world.CreateBomHandler().Handle(
            new CreateBomCommand(new CreateBomRequest(fgSkuId, 1, null,
                new[] { new CreateBomLineItem(Guid.NewGuid(), null, 1m, null) })),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("conflict");
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task CreateBom_SameVersionForDifferentSku_Succeeds()
    {
        var world = new World();
        world.SeedBom(Guid.NewGuid(), version: 1);

        var result = await world.CreateBomHandler().Handle(
            new CreateBomCommand(new CreateBomRequest(Guid.NewGuid(), 1, null,
                new[] { new CreateBomLineItem(Guid.NewGuid(), null, 1m, null) })),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
    }

    [Fact]
    public async Task AddBomLine_ToDraftBom_Succeeds_ReturnsBomWithNewLine()
    {
        var world = new World();
        var (bom, _) = world.SeedBom(Guid.NewGuid(), version: 1);
        var rawSkuId = Guid.NewGuid();

        var result = await world.AddBomLineHandler().Handle(
            new AddBomLineCommand(bom.Id, new AddBomLineRequest(rawSkuId, null, 2m, 10m)),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Lines.Should().HaveCount(2);
        result.Value.Lines.Should().Contain(l => l.RawSkuId == rawSkuId && l.QtyPerUnit == 2m);
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task AddBomLine_ToActiveBom_Fails()
    {
        var world = new World();
        var (bom, _) = world.SeedActiveBom(Guid.NewGuid(), version: 1);

        var result = await world.AddBomLineHandler().Handle(
            new AddBomLineCommand(bom.Id, new AddBomLineRequest(Guid.NewGuid(), null, 1m, null)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task AddBomLine_DuplicateRawSku_ReturnsConflict()
    {
        var world = new World();
        var rawSkuId = Guid.NewGuid();
        var (bom, _) = world.SeedBom(Guid.NewGuid(), version: 1, rawSkuId: rawSkuId);

        var result = await world.AddBomLineHandler().Handle(
            new AddBomLineCommand(bom.Id, new AddBomLineRequest(rawSkuId, null, 1m, null)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("conflict");
    }

    [Fact]
    public async Task RemoveBomLine_FromDraftBom_Succeeds()
    {
        var world = new World();
        var (bom, lines) = world.SeedBom(Guid.NewGuid(), version: 1);

        var result = await world.RemoveBomLineHandler().Handle(
            new RemoveBomLineCommand(bom.Id, lines[0].Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Lines.Should().BeEmpty();
    }

    [Fact]
    public async Task RemoveBomLine_LineFromAnotherBom_ReturnsNotFound()
    {
        var world = new World();
        var (bom, _) = world.SeedBom(Guid.NewGuid(), version: 1);
        var (_, otherLines) = world.SeedBom(Guid.NewGuid(), version: 1);

        var result = await world.RemoveBomLineHandler().Handle(
            new RemoveBomLineCommand(bom.Id, otherLines[0].Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task ActivateBom_Succeeds()
    {
        var world = new World();
        var (bom, _) = world.SeedBom(Guid.NewGuid(), version: 1);

        var result = await world.ActivateBomHandler().Handle(
            new ActivateBomCommand(bom.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(Bom.Active);
    }

    [Fact]
    public async Task ActivateBom_WhenAnotherActiveExistsForSku_Fails()
    {
        var world = new World();
        var fgSkuId = Guid.NewGuid();
        world.SeedActiveBom(fgSkuId, version: 1);
        var (draft, _) = world.SeedBom(fgSkuId, version: 2);

        var result = await world.ActivateBomHandler().Handle(
            new ActivateBomCommand(draft.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        draft.Status.Should().Be(Bom.Draft);
    }

    [Fact]
    public async Task ArchiveBom_Succeeds_FromActive_AndFails_FromDraft()
    {
        var world = new World();
        var (active, _) = world.SeedActiveBom(Guid.NewGuid(), version: 1);
        var (draft, _) = world.SeedBom(Guid.NewGuid(), version: 1);

        var archived = await world.ArchiveBomHandler().Handle(
            new ArchiveBomCommand(active.Id), CancellationToken.None);
        archived.IsSuccess.Should().BeTrue();
        archived.Value!.Status.Should().Be(Bom.Archived);

        var failed = await world.ArchiveBomHandler().Handle(
            new ArchiveBomCommand(draft.Id), CancellationToken.None);
        failed.IsFailure.Should().BeTrue();
        draft.Status.Should().Be(Bom.Draft);
    }

    // ------------------------------------------------------------------
    // Work centre commands.
    // ------------------------------------------------------------------

    [Fact]
    public async Task CreateWorkCentre_Succeeds()
    {
        var world = new World();

        var result = await world.CreateWorkCentreHandler().Handle(
            new CreateWorkCentreCommand(new CreateWorkCentreRequest("WC-1", "Line 1", 10m, null)),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Code.Should().Be("WC-1");
        result.Value.Name.Should().Be("Line 1");
        result.Value.CapacityPerDay.Should().Be(10m);
    }

    [Fact]
    public async Task CreateWorkCentre_DuplicateCode_ReturnsConflict()
    {
        var world = new World();
        world.SeedWorkCentre("WC-1");

        var result = await world.CreateWorkCentreHandler().Handle(
            new CreateWorkCentreCommand(new CreateWorkCentreRequest("WC-1", "Other line", null, null)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("conflict");
    }

    [Fact]
    public async Task UpdateWorkCentre_Succeeds_AndCodeNeverChanges()
    {
        var world = new World();
        var centre = world.SeedWorkCentre("WC-1");

        var result = await world.UpdateWorkCentreHandler().Handle(
            new UpdateWorkCentreCommand(centre.Id, new UpdateWorkCentreRequest("Line 1 — renamed", 20m, null)),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Name.Should().Be("Line 1 — renamed");
        result.Value.CapacityPerDay.Should().Be(20m);
        result.Value.Code.Should().Be("WC-1");
    }

    [Fact]
    public async Task UpdateWorkCentre_UnknownId_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.UpdateWorkCentreHandler().Handle(
            new UpdateWorkCentreCommand(Guid.NewGuid(), new UpdateWorkCentreRequest("X", null, null)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task DeleteWorkCentre_Succeeds_AndRemovesRow()
    {
        var world = new World();
        var centre = world.SeedWorkCentre("WC-1");

        var result = await world.DeleteWorkCentreHandler().Handle(
            new DeleteWorkCentreCommand(centre.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        (await world.WorkCentres.GetByIdAsync(centre.Id)).Should().BeNull();
    }

    // ------------------------------------------------------------------
    // Work order commands.
    // ------------------------------------------------------------------

    [Fact]
    public async Task CreateWorkOrder_Succeeds_ReturnsResponse_AndOutboxCarriesWorkOrderId()
    {
        var world = new World();
        var fgSkuId = Guid.NewGuid();
        var (bom, _) = world.SeedActiveBom(fgSkuId, version: 1);

        var result = await world.CreateWorkOrderHandler().Handle(
            new CreateWorkOrderCommand(new CreateWorkOrderRequest("WO-3001", bom.Id, fgSkuId, Guid.NewGuid(), 5m, Today, null, null)),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.WoNumber.Should().Be("WO-3001");
        result.Value.Status.Should().Be(WorkOrder.Draft);
        result.Value.QtyPlanned.Should().Be(5m);

        world.Outbox.Written.Should().ContainSingle();
        var (aggregateType, aggregateId, eventType, payload) = world.Outbox.Written[0];
        aggregateType.Should().Be("WorkOrder");
        aggregateId.Should().Be(result.Value.Id);
        eventType.Should().Be(nameof(ProductionWorkOrderCreated));
        ((ProductionWorkOrderCreated)payload).WorkOrderId.Should().Be(result.Value.Id);
        ((ProductionWorkOrderCreated)payload).WoNumber.Should().Be("WO-3001");
    }

    [Fact]
    public async Task CreateWorkOrder_BomNotFound_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.CreateWorkOrderHandler().Handle(
            new CreateWorkOrderCommand(new CreateWorkOrderRequest("WO-3001", Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 5m, Today, null, null)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task CreateWorkOrder_BomNotActive_Fails()
    {
        var world = new World();
        var fgSkuId = Guid.NewGuid();
        var (bom, _) = world.SeedBom(fgSkuId, version: 1);

        var result = await world.CreateWorkOrderHandler().Handle(
            new CreateWorkOrderCommand(new CreateWorkOrderRequest("WO-3001", bom.Id, fgSkuId, Guid.NewGuid(), 5m, Today, null, null)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task CreateWorkOrder_FgSkuMismatch_Fails()
    {
        var world = new World();
        var (bom, _) = world.SeedActiveBom(Guid.NewGuid(), version: 1);

        var result = await world.CreateWorkOrderHandler().Handle(
            new CreateWorkOrderCommand(new CreateWorkOrderRequest("WO-3001", bom.Id, Guid.NewGuid(), Guid.NewGuid(), 5m, Today, null, null)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task CreateWorkOrder_DuplicateWoNumber_ReturnsConflict()
    {
        var world = new World();
        var fgSkuId = Guid.NewGuid();
        var (bom, _) = world.SeedActiveBom(fgSkuId, version: 1);
        world.SeedWorkOrder(bom, woNumber: "WO-3001");

        var result = await world.CreateWorkOrderHandler().Handle(
            new CreateWorkOrderCommand(new CreateWorkOrderRequest("WO-3001", bom.Id, fgSkuId, Guid.NewGuid(), 5m, Today, null, null)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("conflict");
    }

    [Fact]
    public async Task CreateWorkOrder_IdempotencyReplay_ReturnsOriginal_NoSecondRow_NoSecondOutbox()
    {
        var world = new World();
        var fgSkuId = Guid.NewGuid();
        var (bom, _) = world.SeedActiveBom(fgSkuId, version: 1);

        var first = await world.CreateWorkOrderHandler().Handle(
            new CreateWorkOrderCommand(new CreateWorkOrderRequest("WO-3001", bom.Id, fgSkuId, Guid.NewGuid(), 5m, Today, null, "key-1")),
            CancellationToken.None);
        first.IsSuccess.Should().BeTrue();

        var replay = await world.CreateWorkOrderHandler().Handle(
            new CreateWorkOrderCommand(new CreateWorkOrderRequest("WO-3001", bom.Id, fgSkuId, Guid.NewGuid(), 5m, Today, null, "key-1")),
            CancellationToken.None);

        replay.IsSuccess.Should().BeTrue();
        replay.Value!.Id.Should().Be(first.Value!.Id);
        (await world.WorkOrders.ListAsync(null, new PaginationParams(1, 10))).Total.Should().Be(1);
        world.Outbox.Written.Should().ContainSingle();
    }

    [Fact]
    public async Task ReleaseWorkOrder_Succeeds_AndOutboxCarriesWorkOrderId()
    {
        var world = new World();
        var (bom, _) = world.SeedActiveBom(Guid.NewGuid(), version: 1);
        var order = world.SeedWorkOrder(bom);

        var result = await world.ReleaseWorkOrderHandler().Handle(
            new ReleaseWorkOrderCommand(order.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(WorkOrder.Released);
        world.Outbox.Written.Should().ContainSingle();
        var (aggregateType, aggregateId, eventType, payload) = world.Outbox.Written[0];
        aggregateType.Should().Be("WorkOrder");
        aggregateId.Should().Be(order.Id);
        eventType.Should().Be(nameof(ProductionWorkOrderReleased));
        ((ProductionWorkOrderReleased)payload).WorkOrderId.Should().Be(order.Id);
    }

    [Fact]
    public async Task ReleaseWorkOrder_FromInProgress_Fails()
    {
        var world = new World();
        var order = world.SeedInProgressOrder();

        var result = await world.ReleaseWorkOrderHandler().Handle(
            new ReleaseWorkOrderCommand(order.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        order.Status.Should().Be(WorkOrder.InProgress);
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task StartWorkOrder_Succeeds_FromReleased_AndFails_FromDraft()
    {
        var world = new World();
        var released = world.SeedReleasedOrder();
        var (draftBom, _) = world.SeedActiveBom(Guid.NewGuid(), version: 1);
        var draft = world.SeedWorkOrder(draftBom);

        var started = await world.StartWorkOrderHandler().Handle(
            new StartWorkOrderCommand(released.Id), CancellationToken.None);
        started.IsSuccess.Should().BeTrue();
        started.Value!.Status.Should().Be(WorkOrder.InProgress);

        var failed = await world.StartWorkOrderHandler().Handle(
            new StartWorkOrderCommand(draft.Id), CancellationToken.None);
        failed.IsFailure.Should().BeTrue();
        draft.Status.Should().Be(WorkOrder.Draft);
    }

    [Fact]
    public async Task SubmitWorkOrderForQc_Succeeds_FromInProgress_AndFails_FromDraft()
    {
        var world = new World();
        var inProgress = world.SeedInProgressOrder();
        var (draftBom, _) = world.SeedActiveBom(Guid.NewGuid(), version: 1);
        var draft = world.SeedWorkOrder(draftBom);

        var submitted = await world.SubmitWorkOrderForQcHandler().Handle(
            new SubmitWorkOrderForQcCommand(inProgress.Id), CancellationToken.None);
        submitted.IsSuccess.Should().BeTrue();
        submitted.Value!.Status.Should().Be(WorkOrder.QcPending);

        var failed = await world.SubmitWorkOrderForQcHandler().Handle(
            new SubmitWorkOrderForQcCommand(draft.Id), CancellationToken.None);
        failed.IsFailure.Should().BeTrue();
    }

    [Fact]
    public async Task CompleteWorkOrder_Succeeds_AndOutboxCarriesWorkOrderId()
    {
        var world = new World();
        var order = world.SeedQcPendingOrder();

        var result = await world.CompleteWorkOrderHandler().Handle(
            new CompleteWorkOrderCommand(order.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(WorkOrder.Completed);
        world.Outbox.Written.Should().ContainSingle();
        var (aggregateType, aggregateId, eventType, payload) = world.Outbox.Written[0];
        aggregateType.Should().Be("WorkOrder");
        aggregateId.Should().Be(order.Id);
        eventType.Should().Be(nameof(ProductionWorkOrderCompleted));
        ((ProductionWorkOrderCompleted)payload).WorkOrderId.Should().Be(order.Id);
    }

    [Fact]
    public async Task CompleteWorkOrder_FromInProgress_Fails()
    {
        var world = new World();
        var order = world.SeedInProgressOrder();

        var result = await world.CompleteWorkOrderHandler().Handle(
            new CompleteWorkOrderCommand(order.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        order.Status.Should().Be(WorkOrder.InProgress);
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task CloseWorkOrder_Succeeds_FromCompleted_AndFails_FromDraft()
    {
        var world = new World();
        var completed = world.SeedQcPendingOrder();
        completed.RecordReceipt(5m);
        completed.Complete();
        var (draftBom, _) = world.SeedActiveBom(Guid.NewGuid(), version: 1);
        var draft = world.SeedWorkOrder(draftBom);

        var closed = await world.CloseWorkOrderHandler().Handle(
            new CloseWorkOrderCommand(completed.Id), CancellationToken.None);
        closed.IsSuccess.Should().BeTrue();
        closed.Value!.Status.Should().Be(WorkOrder.Closed);

        var failed = await world.CloseWorkOrderHandler().Handle(
            new CloseWorkOrderCommand(draft.Id), CancellationToken.None);
        failed.IsFailure.Should().BeTrue();
    }

    [Fact]
    public async Task CancelWorkOrder_Succeeds_FromDraft_AndFails_FromCompleted()
    {
        var world = new World();
        var (draftBom, _) = world.SeedActiveBom(Guid.NewGuid(), version: 1);
        var draft = world.SeedWorkOrder(draftBom);
        var completed = world.SeedQcPendingOrder();
        completed.RecordReceipt(5m);
        completed.Complete();

        var cancelled = await world.CancelWorkOrderHandler().Handle(
            new CancelWorkOrderCommand(draft.Id), CancellationToken.None);
        cancelled.IsSuccess.Should().BeTrue();
        cancelled.Value!.Status.Should().Be(WorkOrder.Cancelled);

        var failed = await world.CancelWorkOrderHandler().Handle(
            new CancelWorkOrderCommand(completed.Id), CancellationToken.None);
        failed.IsFailure.Should().BeTrue();
        completed.Status.Should().Be(WorkOrder.Completed);
    }

    [Fact]
    public async Task WorkOrder_UnknownId_ReturnsNotFound()
    {
        var world = new World();
        var missing = Guid.NewGuid();

        (await world.ReleaseWorkOrderHandler().Handle(new ReleaseWorkOrderCommand(missing), CancellationToken.None))
            .Error!.Code.Should().Be("not_found");
        (await world.StartWorkOrderHandler().Handle(new StartWorkOrderCommand(missing), CancellationToken.None))
            .Error!.Code.Should().Be("not_found");
        (await world.CompleteWorkOrderHandler().Handle(new CompleteWorkOrderCommand(missing), CancellationToken.None))
            .Error!.Code.Should().Be("not_found");
        (await world.CloseWorkOrderHandler().Handle(new CloseWorkOrderCommand(missing), CancellationToken.None))
            .Error!.Code.Should().Be("not_found");
        (await world.CancelWorkOrderHandler().Handle(new CancelWorkOrderCommand(missing), CancellationToken.None))
            .Error!.Code.Should().Be("not_found");
    }

    // ------------------------------------------------------------------
    // Raw material issues.
    // ------------------------------------------------------------------

    [Fact]
    public async Task IssueRawMaterial_Succeeds_FirstIssueStartsReleasedOrder_AndOutboxCarriesIssueId()
    {
        var world = new World();
        var rawSkuId = Guid.NewGuid();
        var (bom, _) = world.SeedActiveBom(Guid.NewGuid(), version: 1, rawSkuId: rawSkuId, qtyPerUnit: 1m, scrapPct: 0m);
        var order = world.SeedWorkOrder(bom);
        order.Release();

        var result = await world.IssueRawMaterialHandler().Handle(
            new IssueRawMaterialCommand(new IssueRawMaterialRequest(order.Id, rawSkuId, 3m, null)),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.WoId.Should().Be(order.Id);
        result.Value.QtyIssued.Should().Be(3m);
        order.Status.Should().Be(WorkOrder.InProgress);

        world.Outbox.Written.Should().ContainSingle();
        var (aggregateType, aggregateId, eventType, payload) = world.Outbox.Written[0];
        aggregateType.Should().Be("RawMaterialIssue");
        aggregateId.Should().Be(result.Value.Id);
        eventType.Should().Be(nameof(ProductionRawMaterialIssued));
        ((ProductionRawMaterialIssued)payload).RawMaterialIssueId.Should().Be(result.Value.Id);
        ((ProductionRawMaterialIssued)payload).QtyIssued.Should().Be(3m);
    }

    [Fact]
    public async Task IssueRawMaterial_OverRequirement_Fails()
    {
        var world = new World();
        var rawSkuId = Guid.NewGuid();
        var (bom, _) = world.SeedActiveBom(Guid.NewGuid(), version: 1, rawSkuId: rawSkuId, qtyPerUnit: 1m, scrapPct: 0m);
        var order = world.SeedWorkOrder(bom, qtyPlanned: 5m);
        order.Release();

        var first = await world.IssueRawMaterialHandler().Handle(
            new IssueRawMaterialCommand(new IssueRawMaterialRequest(order.Id, rawSkuId, 3m, null)),
            CancellationToken.None);
        first.IsSuccess.Should().BeTrue();

        var second = await world.IssueRawMaterialHandler().Handle(
            new IssueRawMaterialCommand(new IssueRawMaterialRequest(order.Id, rawSkuId, 3m, null)),
            CancellationToken.None);

        second.IsFailure.Should().BeTrue();
        second.Error!.Code.Should().Be("validation");
        second.Error.Message.Should().Contain("would exceed the BOM requirement of 5");
        (await world.Issues.ListAsync(null, new PaginationParams(1, 10))).Total.Should().Be(1);
    }

    [Fact]
    public async Task IssueRawMaterial_ScrapAllowance_IncludedInRequirement()
    {
        var world = new World();
        var rawSkuId = Guid.NewGuid();
        // 1 unit × 5 planned × (1 + 20%) = 6 allowed.
        var (bom, _) = world.SeedActiveBom(Guid.NewGuid(), version: 1, rawSkuId: rawSkuId, qtyPerUnit: 1m, scrapPct: 20m);
        var order = world.SeedWorkOrder(bom, qtyPlanned: 5m);
        order.Release();

        var within = await world.IssueRawMaterialHandler().Handle(
            new IssueRawMaterialCommand(new IssueRawMaterialRequest(order.Id, rawSkuId, 6m, null)),
            CancellationToken.None);
        within.IsSuccess.Should().BeTrue();

        var over = await world.IssueRawMaterialHandler().Handle(
            new IssueRawMaterialCommand(new IssueRawMaterialRequest(order.Id, rawSkuId, 1m, null)),
            CancellationToken.None);
        over.IsFailure.Should().BeTrue();
    }

    [Fact]
    public async Task IssueRawMaterial_RawSkuNotOnBom_Fails()
    {
        var world = new World();
        var (bom, _) = world.SeedActiveBom(Guid.NewGuid(), version: 1);
        var order = world.SeedWorkOrder(bom);
        order.Release();

        var result = await world.IssueRawMaterialHandler().Handle(
            new IssueRawMaterialCommand(new IssueRawMaterialRequest(order.Id, Guid.NewGuid(), 1m, null)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task IssueRawMaterial_OnDraftOrder_Fails()
    {
        var world = new World();
        var rawSkuId = Guid.NewGuid();
        var (bom, _) = world.SeedActiveBom(Guid.NewGuid(), version: 1, rawSkuId: rawSkuId);
        var order = world.SeedWorkOrder(bom);

        var result = await world.IssueRawMaterialHandler().Handle(
            new IssueRawMaterialCommand(new IssueRawMaterialRequest(order.Id, rawSkuId, 1m, null)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    // ------------------------------------------------------------------
    // Production receipts.
    // ------------------------------------------------------------------

    [Fact]
    public async Task PostProductionReceipt_Succeeds_UpdatesQtyProduced_AndOutboxCarriesReceiptId()
    {
        var world = new World();
        var order = world.SeedQcPendingOrder();
        world.SeedQcPass(order.Id);

        var result = await world.PostProductionReceiptHandler().Handle(
            new PostProductionReceiptCommand(new PostProductionReceiptRequest(order.Id, order.FgSkuId, 5m, null)),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.WoId.Should().Be(order.Id);
        result.Value.QtyReceived.Should().Be(5m);
        order.QtyProduced.Should().Be(5m);
        order.IsFullyProduced.Should().BeTrue();

        world.Outbox.Written.Should().ContainSingle();
        var (aggregateType, aggregateId, eventType, payload) = world.Outbox.Written[0];
        aggregateType.Should().Be("ProductionReceipt");
        aggregateId.Should().Be(result.Value.Id);
        eventType.Should().Be(nameof(ProductionReceiptPosted));
        ((ProductionReceiptPosted)payload).ProductionReceiptId.Should().Be(result.Value.Id);
        ((ProductionReceiptPosted)payload).QtyReceived.Should().Be(5m);
    }

    [Fact]
    public async Task PostProductionReceipt_WithoutPassQc_Fails()
    {
        var world = new World();
        var order = world.SeedQcPendingOrder();

        var result = await world.PostProductionReceiptHandler().Handle(
            new PostProductionReceiptCommand(new PostProductionReceiptRequest(order.Id, order.FgSkuId, 5m, null)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        order.QtyProduced.Should().Be(0m);
    }

    [Fact]
    public async Task PostProductionReceipt_WithFailedQcOnly_Fails()
    {
        var world = new World();
        var order = world.SeedQcPendingOrder();
        world.SeedQc(order.Id, QcInspection.Fail);

        var result = await world.PostProductionReceiptHandler().Handle(
            new PostProductionReceiptCommand(new PostProductionReceiptRequest(order.Id, order.FgSkuId, 5m, null)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
    }

    [Fact]
    public async Task PostProductionReceipt_OverReceipt_Fails()
    {
        var world = new World();
        var order = world.SeedQcPendingOrder();
        world.SeedQcPass(order.Id);

        var result = await world.PostProductionReceiptHandler().Handle(
            new PostProductionReceiptCommand(new PostProductionReceiptRequest(order.Id, order.FgSkuId, 6m, null)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        order.QtyProduced.Should().Be(0m);
        (await world.Receipts.ListAsync(null, new PaginationParams(1, 10))).Total.Should().Be(0);
    }

    [Fact]
    public async Task PostProductionReceipt_WrongFgSku_Fails()
    {
        var world = new World();
        var order = world.SeedQcPendingOrder();
        world.SeedQcPass(order.Id);

        var result = await world.PostProductionReceiptHandler().Handle(
            new PostProductionReceiptCommand(new PostProductionReceiptRequest(order.Id, Guid.NewGuid(), 5m, null)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    // ------------------------------------------------------------------
    // QC inspections, by-products, scrap.
    // ------------------------------------------------------------------

    [Fact]
    public async Task RecordQcInspection_Succeeds_UpperCasesReferenceType()
    {
        var world = new World();
        var referenceId = Guid.NewGuid();

        var result = await world.RecordQcInspectionHandler().Handle(
            new RecordQcInspectionCommand(new RecordQcInspectionRequest("work_order", referenceId, null, QcInspection.Pass, "OK")),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.ReferenceType.Should().Be("WORK_ORDER");
        result.Value.ReferenceId.Should().Be(referenceId);
        result.Value.Result.Should().Be(QcInspection.Pass);
    }

    [Fact]
    public async Task RecordByProduct_Succeeds_OnlyOnInProgressOrQcPending()
    {
        var world = new World();
        var order = world.SeedInProgressOrder();
        var skuId = Guid.NewGuid();

        var result = await world.RecordByProductHandler().Handle(
            new RecordByProductCommand(new RecordByProductRequest(order.Id, skuId, 1m, ByProduct.Restock)),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.WoId.Should().Be(order.Id);
        result.Value.Disposal.Should().Be(ByProduct.Restock);
    }

    [Fact]
    public async Task RecordByProduct_OnDraftOrder_Fails()
    {
        var world = new World();
        var (bom, _) = world.SeedActiveBom(Guid.NewGuid(), version: 1);
        var order = world.SeedWorkOrder(bom);

        var result = await world.RecordByProductHandler().Handle(
            new RecordByProductCommand(new RecordByProductRequest(order.Id, Guid.NewGuid(), 1m, ByProduct.Scrap)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
    }

    [Fact]
    public async Task RecordScrap_Succeeds_AndFails_OnDraftOrder()
    {
        var world = new World();
        var order = world.SeedQcPendingOrder();

        var recorded = await world.RecordScrapHandler().Handle(
            new RecordScrapCommand(new RecordScrapRequest(order.Id, Guid.NewGuid(), 1m, "DAMAGED")),
            CancellationToken.None);
        recorded.IsSuccess.Should().BeTrue();
        recorded.Value!.ReasonCode.Should().Be("DAMAGED");

        var (bom, _) = world.SeedActiveBom(Guid.NewGuid(), version: 1);
        var draft = world.SeedWorkOrder(bom);

        var failed = await world.RecordScrapHandler().Handle(
            new RecordScrapCommand(new RecordScrapRequest(draft.Id, Guid.NewGuid(), 1m, "DAMAGED")),
            CancellationToken.None);
        failed.IsFailure.Should().BeTrue();
    }

    // ------------------------------------------------------------------
    // Subcontractors and subcontract orders.
    // ------------------------------------------------------------------

    [Fact]
    public async Task CreateSubcontractor_Succeeds_StartsActive()
    {
        var world = new World();
        var supplierId = Guid.NewGuid();

        var result = await world.CreateSubcontractorHandler().Handle(
            new CreateSubcontractorCommand(new CreateSubcontractorRequest(supplierId, "Stitching")),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.SupplierId.Should().Be(supplierId);
        result.Value.Status.Should().Be(Subcontractor.Active);
    }

    [Fact]
    public async Task CreateSubcontractor_DuplicateSupplier_ReturnsConflict()
    {
        var world = new World();
        var supplierId = Guid.NewGuid();
        world.SeedSubcontractor(supplierId);

        var result = await world.CreateSubcontractorHandler().Handle(
            new CreateSubcontractorCommand(new CreateSubcontractorRequest(supplierId, null)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("conflict");
    }

    [Fact]
    public async Task ActivateSubcontractor_AlreadyActive_Fails_AndDeactivateThenActivate_Succeeds()
    {
        var world = new World();
        var subcontractor = world.SeedSubcontractor(Guid.NewGuid());

        var alreadyActive = await world.ActivateSubcontractorHandler().Handle(
            new ActivateSubcontractorCommand(subcontractor.Id), CancellationToken.None);
        alreadyActive.IsFailure.Should().BeTrue();

        var deactivated = await world.DeactivateSubcontractorHandler().Handle(
            new DeactivateSubcontractorCommand(subcontractor.Id), CancellationToken.None);
        deactivated.IsSuccess.Should().BeTrue();
        deactivated.Value!.Status.Should().Be(Subcontractor.Inactive);

        var activated = await world.ActivateSubcontractorHandler().Handle(
            new ActivateSubcontractorCommand(subcontractor.Id), CancellationToken.None);
        activated.IsSuccess.Should().BeTrue();
        activated.Value!.Status.Should().Be(Subcontractor.Active);
    }

    [Fact]
    public async Task DeleteSubcontractor_Succeeds_WhenNoLiveOrders()
    {
        var world = new World();
        var subcontractor = world.SeedSubcontractor(Guid.NewGuid());

        var result = await world.DeleteSubcontractorHandler().Handle(
            new DeleteSubcontractorCommand(subcontractor.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        (await world.Subcontractors.GetByIdAsync(subcontractor.Id)).Should().BeNull();
    }

    [Fact]
    public async Task DeleteSubcontractor_WithDraftOrder_ReturnsConflict_ButCancelledOrder_AllowsDelete()
    {
        var world = new World();
        var subcontractor = world.SeedSubcontractor(Guid.NewGuid());
        var order = world.SeedWorkOrder(world.SeedActiveBom(Guid.NewGuid(), version: 1).Bom);
        var live = world.SeedSubcontractOrder(subcontractor.Id, order.Id);

        var blocked = await world.DeleteSubcontractorHandler().Handle(
            new DeleteSubcontractorCommand(subcontractor.Id), CancellationToken.None);
        blocked.IsFailure.Should().BeTrue();
        blocked.Error!.Code.Should().Be("conflict");

        live.Cancel();
        var allowed = await world.DeleteSubcontractorHandler().Handle(
            new DeleteSubcontractorCommand(subcontractor.Id), CancellationToken.None);
        allowed.IsSuccess.Should().BeTrue();
    }

    [Fact]
    public async Task CreateSubcontractOrder_Succeeds()
    {
        var world = new World();
        var subcontractor = world.SeedSubcontractor(Guid.NewGuid());
        var order = world.SeedWorkOrder(world.SeedActiveBom(Guid.NewGuid(), version: 1).Bom);

        var result = await world.CreateSubcontractOrderHandler().Handle(
            new CreateSubcontractOrderCommand(new CreateSubcontractOrderRequest(subcontractor.Id, order.Id, 3m)),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(SubcontractOrder.Draft);
        result.Value.Qty.Should().Be(3m);
    }

    [Fact]
    public async Task CreateSubcontractOrder_InactiveSubcontractor_Fails()
    {
        var world = new World();
        var subcontractor = world.SeedSubcontractor(Guid.NewGuid());
        subcontractor.Deactivate();
        var order = world.SeedWorkOrder(world.SeedActiveBom(Guid.NewGuid(), version: 1).Bom);

        var result = await world.CreateSubcontractOrderHandler().Handle(
            new CreateSubcontractOrderCommand(new CreateSubcontractOrderRequest(subcontractor.Id, order.Id, 3m)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
    }

    [Fact]
    public async Task SubcontractOrder_FullLifecycle_ThroughHandlers()
    {
        var world = new World();
        var subcontractor = world.SeedSubcontractor(Guid.NewGuid());
        var order = world.SeedWorkOrder(world.SeedActiveBom(Guid.NewGuid(), version: 1).Bom);
        var subOrder = world.SeedSubcontractOrder(subcontractor.Id, order.Id);

        var sent = await world.SendSubcontractOrderHandler().Handle(
            new SendSubcontractOrderCommand(subOrder.Id), CancellationToken.None);
        sent.IsSuccess.Should().BeTrue();
        sent.Value!.Status.Should().Be(SubcontractOrder.Sent);

        var received = await world.MarkSubcontractOrderReceivedHandler().Handle(
            new MarkSubcontractOrderReceivedCommand(subOrder.Id), CancellationToken.None);
        received.IsSuccess.Should().BeTrue();
        received.Value!.Status.Should().Be(SubcontractOrder.Received);

        var closed = await world.CloseSubcontractOrderHandler().Handle(
            new CloseSubcontractOrderCommand(subOrder.Id), CancellationToken.None);
        closed.IsSuccess.Should().BeTrue();
        closed.Value!.Status.Should().Be(SubcontractOrder.Closed);
    }

    [Fact]
    public async Task CancelSubcontractOrder_FromDraft_Succeeds_ButNotFromReceived()
    {
        var world = new World();
        var subcontractor = world.SeedSubcontractor(Guid.NewGuid());
        var order = world.SeedWorkOrder(world.SeedActiveBom(Guid.NewGuid(), version: 1).Bom);
        var draft = world.SeedSubcontractOrder(subcontractor.Id, order.Id);
        var received = world.SeedSubcontractOrder(subcontractor.Id, order.Id);
        received.Send();
        received.MarkReceived();

        var cancelled = await world.CancelSubcontractOrderHandler().Handle(
            new CancelSubcontractOrderCommand(draft.Id), CancellationToken.None);
        cancelled.IsSuccess.Should().BeTrue();

        var failed = await world.CancelSubcontractOrderHandler().Handle(
            new CancelSubcontractOrderCommand(received.Id), CancellationToken.None);
        failed.IsFailure.Should().BeTrue();
        received.Status.Should().Be(SubcontractOrder.Received);
    }

    // ------------------------------------------------------------------
    // Production costs.
    // ------------------------------------------------------------------

    [Fact]
    public async Task RecordProductionCost_Succeeds_ReturnsTotalAndDefaultBasis()
    {
        var world = new World();
        var order = world.SeedWorkOrder(world.SeedActiveBom(Guid.NewGuid(), version: 1).Bom);

        var result = await world.RecordProductionCostHandler().Handle(
            new RecordProductionCostCommand(new RecordProductionCostRequest(order.Id, 100m, 20m, 10m, null)),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.TotalCost.Should().Be(130m);
        result.Value.CostingBasis.Should().Be(ProductionCost.WeightedAverage);
    }

    [Fact]
    public async Task RecordProductionCost_SecondForSameOrder_ReturnsConflict()
    {
        var world = new World();
        var order = world.SeedWorkOrder(world.SeedActiveBom(Guid.NewGuid(), version: 1).Bom);
        await world.RecordProductionCostHandler().Handle(
            new RecordProductionCostCommand(new RecordProductionCostRequest(order.Id, 100m, 20m, 10m, null)),
            CancellationToken.None);

        var second = await world.RecordProductionCostHandler().Handle(
            new RecordProductionCostCommand(new RecordProductionCostRequest(order.Id, 50m, 5m, 5m, null)),
            CancellationToken.None);

        second.IsFailure.Should().BeTrue();
        second.Error!.Code.Should().Be("conflict");
    }

    [Fact]
    public async Task RecordProductionCost_UnknownWorkOrder_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.RecordProductionCostHandler().Handle(
            new RecordProductionCostCommand(new RecordProductionCostRequest(Guid.NewGuid(), 100m, 20m, 10m, null)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task UpdateProductionCost_Succeeds_RecomputesTotal()
    {
        var world = new World();
        var order = world.SeedWorkOrder(world.SeedActiveBom(Guid.NewGuid(), version: 1).Bom);
        var created = await world.RecordProductionCostHandler().Handle(
            new RecordProductionCostCommand(new RecordProductionCostRequest(order.Id, 100m, 20m, 10m, null)),
            CancellationToken.None);

        var updated = await world.UpdateProductionCostHandler().Handle(
            new UpdateProductionCostCommand(created.Value!.Id, new UpdateProductionCostRequest(50m, 5m, 5m)),
            CancellationToken.None);

        updated.IsSuccess.Should().BeTrue();
        updated.Value!.TotalCost.Should().Be(60m);
    }

    // ------------------------------------------------------------------
    // Queries.
    // ------------------------------------------------------------------

    [Fact]
    public async Task GetBomById_ReturnsBomWithLines_AndUnknownId_ReturnsNotFound()
    {
        var world = new World();
        var (bom, _) = world.SeedBom(Guid.NewGuid(), version: 1);

        var found = await world.GetBomByIdHandler().Handle(
            new GetBomByIdQuery(bom.Id), CancellationToken.None);
        found.IsSuccess.Should().BeTrue();
        found.Value!.Lines.Should().HaveCount(1);

        var missing = await world.GetBomByIdHandler().Handle(
            new GetBomByIdQuery(Guid.NewGuid()), CancellationToken.None);
        missing.IsFailure.Should().BeTrue();
        missing.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task ListBoms_FiltersByFgSkuId_AndStatus()
    {
        var world = new World();
        var fgSkuId = Guid.NewGuid();
        world.SeedBom(fgSkuId, version: 1);
        world.SeedActiveBom(fgSkuId, version: 2);
        world.SeedBom(Guid.NewGuid(), version: 1);

        var bySku = await world.ListBomsHandler().Handle(
            new ListBomsQuery(new PaginationParams(1, 20), fgSkuId, null, null), CancellationToken.None);
        bySku.IsSuccess.Should().BeTrue();
        bySku.Value!.Total.Should().Be(2);

        var active = await world.ListBomsHandler().Handle(
            new ListBomsQuery(new PaginationParams(1, 20), fgSkuId, null, Bom.Active), CancellationToken.None);
        active.Value!.Total.Should().Be(1);
        active.Value.Items[0].Version.Should().Be(2);
    }

    [Fact]
    public async Task GetActiveBomForSku_ReturnsActive_AndNone_ReturnsNotFound()
    {
        var world = new World();
        var fgSkuId = Guid.NewGuid();
        world.SeedBom(fgSkuId, version: 1);
        var (active, _) = world.SeedActiveBom(fgSkuId, version: 2);

        var found = await world.GetActiveBomForSkuHandler().Handle(
            new GetActiveBomForSkuQuery(fgSkuId), CancellationToken.None);
        found.IsSuccess.Should().BeTrue();
        found.Value!.Id.Should().Be(active.Id);
        found.Value.Lines.Should().HaveCount(1);

        var missing = await world.GetActiveBomForSkuHandler().Handle(
            new GetActiveBomForSkuQuery(Guid.NewGuid()), CancellationToken.None);
        missing.IsFailure.Should().BeTrue();
        missing.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task ListBomLines_ReturnsPagedLines()
    {
        var world = new World();
        var (bom, _) = world.SeedBom(Guid.NewGuid(), version: 1);

        var result = await world.ListBomLinesHandler().Handle(
            new ListBomLinesQuery(bom.Id, new PaginationParams(1, 20)), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Total.Should().Be(1);
    }

    [Fact]
    public async Task GetWorkCentreById_AndListWorkCentres_Search()
    {
        var world = new World();
        var centre = world.SeedWorkCentre("WC-1", "Cutting Line");
        world.SeedWorkCentre("WC-2", "Packing Line");

        var found = await world.GetWorkCentreByIdHandler().Handle(
            new GetWorkCentreByIdQuery(centre.Id), CancellationToken.None);
        found.IsSuccess.Should().BeTrue();
        found.Value!.Code.Should().Be("WC-1");

        var searched = await world.ListWorkCentresHandler().Handle(
            new ListWorkCentresQuery(new PaginationParams(1, 20), "packing"), CancellationToken.None);
        searched.Value!.Total.Should().Be(1);
        searched.Value.Items[0].Code.Should().Be("WC-2");
    }

    [Fact]
    public async Task GetWorkOrderById_AndListWorkOrders_FilterByStatus()
    {
        var world = new World();
        var released = world.SeedReleasedOrder();
        world.SeedWorkOrder(world.SeedActiveBom(Guid.NewGuid(), version: 1).Bom);

        var found = await world.GetWorkOrderByIdHandler().Handle(
            new GetWorkOrderByIdQuery(released.Id), CancellationToken.None);
        found.IsSuccess.Should().BeTrue();
        found.Value!.Status.Should().Be(WorkOrder.Released);

        var listed = await world.ListWorkOrdersHandler().Handle(
            new ListWorkOrdersQuery(new PaginationParams(1, 20), null, null, WorkOrder.Released, null),
            CancellationToken.None);
        listed.Value!.Total.Should().Be(1);
        listed.Value.Items[0].Id.Should().Be(released.Id);
    }

    [Fact]
    public async Task GetRawMaterialIssueById_AndListByWoId()
    {
        var world = new World();
        var rawSkuId = Guid.NewGuid();
        var (bom, _) = world.SeedActiveBom(Guid.NewGuid(), version: 1, rawSkuId: rawSkuId, qtyPerUnit: 1m, scrapPct: 0m);
        var order = world.SeedWorkOrder(bom);
        order.Release();
        var issued = await world.IssueRawMaterialHandler().Handle(
            new IssueRawMaterialCommand(new IssueRawMaterialRequest(order.Id, rawSkuId, 2m, null)),
            CancellationToken.None);
        issued.IsSuccess.Should().BeTrue();

        var found = await world.GetRawMaterialIssueByIdHandler().Handle(
            new GetRawMaterialIssueByIdQuery(issued.Value!.Id), CancellationToken.None);
        found.IsSuccess.Should().BeTrue();
        found.Value!.QtyIssued.Should().Be(2m);

        var listed = await world.ListRawMaterialIssuesHandler().Handle(
            new ListRawMaterialIssuesQuery(new PaginationParams(1, 20), order.Id, null), CancellationToken.None);
        listed.Value!.Total.Should().Be(1);
    }

    [Fact]
    public async Task GetProductionReceiptById_AndListByWoId()
    {
        var world = new World();
        var order = world.SeedQcPendingOrder();
        world.SeedQcPass(order.Id);
        var posted = await world.PostProductionReceiptHandler().Handle(
            new PostProductionReceiptCommand(new PostProductionReceiptRequest(order.Id, order.FgSkuId, 5m, null)),
            CancellationToken.None);
        posted.IsSuccess.Should().BeTrue();

        var found = await world.GetProductionReceiptByIdHandler().Handle(
            new GetProductionReceiptByIdQuery(posted.Value!.Id), CancellationToken.None);
        found.IsSuccess.Should().BeTrue();
        found.Value!.QtyReceived.Should().Be(5m);

        var listed = await world.ListProductionReceiptsHandler().Handle(
            new ListProductionReceiptsQuery(new PaginationParams(1, 20), order.Id, null), CancellationToken.None);
        listed.Value!.Total.Should().Be(1);
    }

    [Fact]
    public async Task GetByProductById_AndListByProducts_FilterByWoIdAndDisposal()
    {
        var world = new World();
        var order = world.SeedInProgressOrder();
        var recorded = await world.RecordByProductHandler().Handle(
            new RecordByProductCommand(new RecordByProductRequest(order.Id, Guid.NewGuid(), 1m, ByProduct.Restock)),
            CancellationToken.None);
        recorded.IsSuccess.Should().BeTrue();

        var found = await world.GetByProductByIdHandler().Handle(
            new GetByProductByIdQuery(recorded.Value!.Id), CancellationToken.None);
        found.IsSuccess.Should().BeTrue();
        found.Value!.Disposal.Should().Be(ByProduct.Restock);

        var missing = await world.GetByProductByIdHandler().Handle(
            new GetByProductByIdQuery(Guid.NewGuid()), CancellationToken.None);
        missing.IsFailure.Should().BeTrue();
        missing.Error!.Code.Should().Be("not_found");

        var listed = await world.ListByProductsHandler().Handle(
            new ListByProductsQuery(new PaginationParams(1, 20), order.Id, null, ByProduct.Restock),
            CancellationToken.None);
        listed.Value!.Total.Should().Be(1);

        var none = await world.ListByProductsHandler().Handle(
            new ListByProductsQuery(new PaginationParams(1, 20), order.Id, null, ByProduct.Scrap),
            CancellationToken.None);
        none.Value!.Total.Should().Be(0);
    }

    [Fact]
    public async Task GetQcInspectionById_AndListQcInspections_FilterByResult()
    {
        var world = new World();
        var order = world.SeedQcPendingOrder();
        var pass = world.SeedQcPass(order.Id);
        world.SeedQc(order.Id, QcInspection.Fail);

        var found = await world.GetQcInspectionByIdHandler().Handle(
            new GetQcInspectionByIdQuery(pass.Id), CancellationToken.None);
        found.IsSuccess.Should().BeTrue();
        found.Value!.Result.Should().Be(QcInspection.Pass);

        var listed = await world.ListQcInspectionsHandler().Handle(
            new ListQcInspectionsQuery(new PaginationParams(1, 20), "WORK_ORDER", order.Id, QcInspection.Fail),
            CancellationToken.None);
        listed.Value!.Total.Should().Be(1);
        listed.Value.Items[0].Result.Should().Be(QcInspection.Fail);
    }

    [Fact]
    public async Task GetScrapRecordById_AndListScrapRecords_FilterByWoId()
    {
        var world = new World();
        var order = world.SeedQcPendingOrder();
        var recorded = await world.RecordScrapHandler().Handle(
            new RecordScrapCommand(new RecordScrapRequest(order.Id, Guid.NewGuid(), 1m, "DAMAGED")),
            CancellationToken.None);
        recorded.IsSuccess.Should().BeTrue();

        var found = await world.GetScrapRecordByIdHandler().Handle(
            new GetScrapRecordByIdQuery(recorded.Value!.Id), CancellationToken.None);
        found.IsSuccess.Should().BeTrue();
        found.Value!.ReasonCode.Should().Be("DAMAGED");

        var listed = await world.ListScrapRecordsHandler().Handle(
            new ListScrapRecordsQuery(new PaginationParams(1, 20), order.Id, null, null),
            CancellationToken.None);
        listed.Value!.Total.Should().Be(1);
    }

    [Fact]
    public async Task GetProductionCostByWorkOrder_ReturnsCost_AndNone_ReturnsNotFound()
    {
        var world = new World();
        var order = world.SeedWorkOrder(world.SeedActiveBom(Guid.NewGuid(), version: 1).Bom);
        var created = await world.RecordProductionCostHandler().Handle(
            new RecordProductionCostCommand(new RecordProductionCostRequest(order.Id, 100m, 20m, 10m, null)),
            CancellationToken.None);

        var found = await world.GetProductionCostByWorkOrderHandler().Handle(
            new GetProductionCostByWorkOrderQuery(order.Id), CancellationToken.None);
        found.IsSuccess.Should().BeTrue();
        found.Value!.Id.Should().Be(created.Value!.Id);
        found.Value.TotalCost.Should().Be(130m);

        var other = world.SeedWorkOrder(world.SeedActiveBom(Guid.NewGuid(), version: 1).Bom);
        var missing = await world.GetProductionCostByWorkOrderHandler().Handle(
            new GetProductionCostByWorkOrderQuery(other.Id), CancellationToken.None);
        missing.IsFailure.Should().BeTrue();
        missing.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task ListProductionCosts_FiltersByCostingBasis()
    {
        var world = new World();
        var order = world.SeedWorkOrder(world.SeedActiveBom(Guid.NewGuid(), version: 1).Bom);
        await world.RecordProductionCostHandler().Handle(
            new RecordProductionCostCommand(new RecordProductionCostRequest(order.Id, 100m, 20m, 10m, null)),
            CancellationToken.None);

        var listed = await world.ListProductionCostsHandler().Handle(
            new ListProductionCostsQuery(new PaginationParams(1, 20), ProductionCost.WeightedAverage),
            CancellationToken.None);
        listed.Value!.Total.Should().Be(1);

        var none = await world.ListProductionCostsHandler().Handle(
            new ListProductionCostsQuery(new PaginationParams(1, 20), "FIFO"),
            CancellationToken.None);
        none.Value!.Total.Should().Be(0);
    }

    [Fact]
    public async Task GetSubcontractOrderById_AndListSubcontractOrders_FilterByStatus()
    {
        var world = new World();
        var subcontractor = world.SeedSubcontractor(Guid.NewGuid());
        var order = world.SeedWorkOrder(world.SeedActiveBom(Guid.NewGuid(), version: 1).Bom);
        var subOrder = world.SeedSubcontractOrder(subcontractor.Id, order.Id);

        var found = await world.GetSubcontractOrderByIdHandler().Handle(
            new GetSubcontractOrderByIdQuery(subOrder.Id), CancellationToken.None);
        found.IsSuccess.Should().BeTrue();
        found.Value!.Status.Should().Be(SubcontractOrder.Draft);

        var listed = await world.ListSubcontractOrdersHandler().Handle(
            new ListSubcontractOrdersQuery(new PaginationParams(1, 20), subcontractor.Id, null, SubcontractOrder.Draft),
            CancellationToken.None);
        listed.Value!.Total.Should().Be(1);

        var none = await world.ListSubcontractOrdersHandler().Handle(
            new ListSubcontractOrdersQuery(new PaginationParams(1, 20), subcontractor.Id, null, SubcontractOrder.Sent),
            CancellationToken.None);
        none.Value!.Total.Should().Be(0);
    }

    [Fact]
    public async Task GetSubcontractorById_AndListSubcontractors_FilterByStatus()
    {
        var world = new World();
        var active = world.SeedSubcontractor(Guid.NewGuid());
        var inactive = world.SeedSubcontractor(Guid.NewGuid());
        inactive.Deactivate();

        var found = await world.GetSubcontractorByIdHandler().Handle(
            new GetSubcontractorByIdQuery(active.Id), CancellationToken.None);
        found.IsSuccess.Should().BeTrue();
        found.Value!.Status.Should().Be(Subcontractor.Active);

        var listed = await world.ListSubcontractorsHandler().Handle(
            new ListSubcontractorsQuery(new PaginationParams(1, 20), Subcontractor.Inactive),
            CancellationToken.None);
        listed.Value!.Total.Should().Be(1);
        listed.Value.Items[0].Id.Should().Be(inactive.Id);
    }

    // ------------------------------------------------------------------
    // World: in-memory fakes + handler factories + seeds.
    // ------------------------------------------------------------------

    private sealed class World
    {
        public FakeDatabase Db { get; } = new();
        public Guid TenantId { get; } = Guid.NewGuid();
        public RecordingOutboxWriter Outbox { get; } = new();
        public FakeUnitOfWork Uow { get; } = new();

        public FakeBomRepository Boms { get; }
        public FakeBomLineRepository Lines { get; }
        public FakeWorkCentreRepository WorkCentres { get; }
        public FakeWorkOrderRepository WorkOrders { get; }
        public FakeRawMaterialIssueRepository Issues { get; }
        public FakeProductionReceiptRepository Receipts { get; }
        public FakeQcInspectionRepository Inspections { get; }
        public FakeByProductRepository ByProducts { get; }
        public FakeScrapRecordRepository ScrapRecords { get; }
        public FakeSubcontractorRepository Subcontractors { get; }
        public FakeSubcontractOrderRepository SubcontractOrders { get; }
        public FakeProductionCostRepository Costs { get; }

        public World()
        {
            Boms = new FakeBomRepository(Db.Boms);
            Lines = new FakeBomLineRepository(Db.BomLines);
            WorkCentres = new FakeWorkCentreRepository(Db.WorkCentres);
            WorkOrders = new FakeWorkOrderRepository(Db.WorkOrders);
            Issues = new FakeRawMaterialIssueRepository(Db.RawMaterialIssues);
            Receipts = new FakeProductionReceiptRepository(Db.ProductionReceipts);
            Inspections = new FakeQcInspectionRepository(Db.QcInspections);
            ByProducts = new FakeByProductRepository(Db.ByProducts);
            ScrapRecords = new FakeScrapRecordRepository(Db.ScrapRecords);
            Subcontractors = new FakeSubcontractorRepository(Db.Subcontractors);
            SubcontractOrders = new FakeSubcontractOrderRepository(Db.SubcontractOrders);
            Costs = new FakeProductionCostRepository(Db.ProductionCosts);
        }

        public ITenantProvider Tenant => new FixedTenantProvider(TenantId);

        public CreateBomCommandHandler CreateBomHandler() => new(Boms, Lines, Uow, Outbox, Tenant);
        public AddBomLineCommandHandler AddBomLineHandler() => new(Boms, Lines, Uow);
        public RemoveBomLineCommandHandler RemoveBomLineHandler() => new(Boms, Lines, Uow);
        public ActivateBomCommandHandler ActivateBomHandler() => new(Boms, Lines, Uow);
        public ArchiveBomCommandHandler ArchiveBomHandler() => new(Boms, Lines, Uow);

        public CreateWorkCentreCommandHandler CreateWorkCentreHandler() => new(WorkCentres, Uow);
        public UpdateWorkCentreCommandHandler UpdateWorkCentreHandler() => new(WorkCentres, Uow);
        public DeleteWorkCentreCommandHandler DeleteWorkCentreHandler() => new(WorkCentres, Uow);

        public CreateWorkOrderCommandHandler CreateWorkOrderHandler() => new(WorkOrders, Boms, Uow, Outbox, Tenant);
        public ReleaseWorkOrderCommandHandler ReleaseWorkOrderHandler() => new(WorkOrders, Uow, Outbox, Tenant);
        public StartWorkOrderCommandHandler StartWorkOrderHandler() => new(WorkOrders, Uow);
        public SubmitWorkOrderForQcCommandHandler SubmitWorkOrderForQcHandler() => new(WorkOrders, Uow);
        public CompleteWorkOrderCommandHandler CompleteWorkOrderHandler() => new(WorkOrders, Uow, Outbox, Tenant);
        public CloseWorkOrderCommandHandler CloseWorkOrderHandler() => new(WorkOrders, Uow);
        public CancelWorkOrderCommandHandler CancelWorkOrderHandler() => new(WorkOrders, Uow);

        public IssueRawMaterialCommandHandler IssueRawMaterialHandler() =>
            new(Issues, WorkOrders, Lines, Uow, Outbox, Tenant);
        public PostProductionReceiptCommandHandler PostProductionReceiptHandler() =>
            new(Receipts, WorkOrders, Inspections, Uow, Outbox, Tenant);
        public RecordQcInspectionCommandHandler RecordQcInspectionHandler() => new(Inspections, Uow);
        public RecordByProductCommandHandler RecordByProductHandler() => new(ByProducts, WorkOrders, Uow);
        public RecordScrapCommandHandler RecordScrapHandler() => new(ScrapRecords, WorkOrders, Uow);

        public CreateSubcontractorCommandHandler CreateSubcontractorHandler() => new(Subcontractors, Uow);
        public ActivateSubcontractorCommandHandler ActivateSubcontractorHandler() => new(Subcontractors, Uow);
        public DeactivateSubcontractorCommandHandler DeactivateSubcontractorHandler() => new(Subcontractors, Uow);
        public DeleteSubcontractorCommandHandler DeleteSubcontractorHandler() => new(Subcontractors, SubcontractOrders, Uow);

        public CreateSubcontractOrderCommandHandler CreateSubcontractOrderHandler() =>
            new(SubcontractOrders, Subcontractors, WorkOrders, Uow);
        public SendSubcontractOrderCommandHandler SendSubcontractOrderHandler() => new(SubcontractOrders, Uow);
        public MarkSubcontractOrderReceivedCommandHandler MarkSubcontractOrderReceivedHandler() => new(SubcontractOrders, Uow);
        public CloseSubcontractOrderCommandHandler CloseSubcontractOrderHandler() => new(SubcontractOrders, Uow);
        public CancelSubcontractOrderCommandHandler CancelSubcontractOrderHandler() => new(SubcontractOrders, Uow);

        public RecordProductionCostCommandHandler RecordProductionCostHandler() => new(Costs, WorkOrders, Uow);
        public UpdateProductionCostCommandHandler UpdateProductionCostHandler() => new(Costs, Uow);

        public GetBomByIdQueryHandler GetBomByIdHandler() => new(Boms, Lines);
        public ListBomsQueryHandler ListBomsHandler() => new(Boms);
        public ListBomLinesQueryHandler ListBomLinesHandler() => new(Lines);
        public GetActiveBomForSkuQueryHandler GetActiveBomForSkuHandler() => new(Boms, Lines);
        public GetWorkCentreByIdQueryHandler GetWorkCentreByIdHandler() => new(WorkCentres);
        public ListWorkCentresQueryHandler ListWorkCentresHandler() => new(WorkCentres);
        public GetWorkOrderByIdQueryHandler GetWorkOrderByIdHandler() => new(WorkOrders);
        public ListWorkOrdersQueryHandler ListWorkOrdersHandler() => new(WorkOrders);
        public GetRawMaterialIssueByIdQueryHandler GetRawMaterialIssueByIdHandler() => new(Issues);
        public ListRawMaterialIssuesQueryHandler ListRawMaterialIssuesHandler() => new(Issues);
        public GetProductionReceiptByIdQueryHandler GetProductionReceiptByIdHandler() => new(Receipts);
        public ListProductionReceiptsQueryHandler ListProductionReceiptsHandler() => new(Receipts);
        public GetByProductByIdQueryHandler GetByProductByIdHandler() => new(ByProducts);
        public ListByProductsQueryHandler ListByProductsHandler() => new(ByProducts);
        public GetQcInspectionByIdQueryHandler GetQcInspectionByIdHandler() => new(Inspections);
        public ListQcInspectionsQueryHandler ListQcInspectionsHandler() => new(Inspections);
        public GetScrapRecordByIdQueryHandler GetScrapRecordByIdHandler() => new(ScrapRecords);
        public ListScrapRecordsQueryHandler ListScrapRecordsHandler() => new(ScrapRecords);
        public GetProductionCostByWorkOrderQueryHandler GetProductionCostByWorkOrderHandler() => new(Costs);
        public ListProductionCostsQueryHandler ListProductionCostsHandler() => new(Costs);
        public GetSubcontractOrderByIdQueryHandler GetSubcontractOrderByIdHandler() => new(SubcontractOrders);
        public ListSubcontractOrdersQueryHandler ListSubcontractOrdersHandler() => new(SubcontractOrders);
        public GetSubcontractorByIdQueryHandler GetSubcontractorByIdHandler() => new(Subcontractors);
        public ListSubcontractorsQueryHandler ListSubcontractorsHandler() => new(Subcontractors);

        public (Bom Bom, IReadOnlyList<BomLine> Lines) SeedBom(Guid fgSkuId, int version,
            Guid? rawSkuId = null, decimal qtyPerUnit = 1m, decimal? scrapPct = null)
        {
            var bom = Bom.Create(fgSkuId, version, null).Value!;
            Boms.Add(bom);
            var line = BomLine.Create(bom.Id, rawSkuId ?? Guid.NewGuid(), null, qtyPerUnit, scrapPct).Value!;
            Lines.Add(line);
            return (bom, new[] { line });
        }

        public (Bom Bom, IReadOnlyList<BomLine> Lines) SeedActiveBom(Guid fgSkuId, int version,
            Guid? rawSkuId = null, decimal qtyPerUnit = 1m, decimal? scrapPct = null)
        {
            var (bom, lines) = SeedBom(fgSkuId, version, rawSkuId, qtyPerUnit, scrapPct);
            Ensure(bom.Activate());
            return (bom, lines);
        }

        public WorkCentre SeedWorkCentre(string code, string name = "Line 1")
        {
            var centre = WorkCentre.Create(code, name, 10m, null).Value!;
            WorkCentres.Add(centre);
            return centre;
        }

        public WorkOrder SeedWorkOrder(Bom bom, decimal qtyPlanned = 5m,
            string woNumber = "WO-3001", string? idempotencyKey = null)
        {
            var order = WorkOrder.Create(woNumber, bom.Id, bom.FgSkuId, Guid.NewGuid(), qtyPlanned, Today, null, idempotencyKey).Value!;
            WorkOrders.Add(order);
            return order;
        }

        public WorkOrder SeedReleasedOrder()
        {
            var (bom, _) = SeedActiveBom(Guid.NewGuid(), version: 1);
            var order = SeedWorkOrder(bom);
            Ensure(order.Release());
            return order;
        }

        public WorkOrder SeedInProgressOrder()
        {
            var order = SeedReleasedOrder();
            Ensure(order.Start());
            return order;
        }

        public WorkOrder SeedQcPendingOrder()
        {
            var order = SeedInProgressOrder();
            Ensure(order.SubmitForQc());
            return order;
        }

        public QcInspection SeedQc(Guid referenceId, string result)
        {
            var inspection = QcInspection.Create(QcInspection.WorkOrderReference, referenceId, null, result, null).Value!;
            Inspections.Add(inspection);
            return inspection;
        }

        public QcInspection SeedQcPass(Guid workOrderId) => SeedQc(workOrderId, QcInspection.Pass);

        public Subcontractor SeedSubcontractor(Guid supplierId, string? capability = null)
        {
            var subcontractor = Subcontractor.Create(supplierId, capability).Value!;
            Subcontractors.Add(subcontractor);
            return subcontractor;
        }

        public SubcontractOrder SeedSubcontractOrder(Guid subcontractorId, Guid workOrderId, decimal qty = 3m)
        {
            var order = SubcontractOrder.Create(subcontractorId, workOrderId, qty).Value!;
            SubcontractOrders.Add(order);
            return order;
        }

        private static void Ensure(Result result)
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
    public List<Bom> Boms { get; } = new();
    public List<BomLine> BomLines { get; } = new();
    public List<WorkCentre> WorkCentres { get; } = new();
    public List<WorkOrder> WorkOrders { get; } = new();
    public List<RawMaterialIssue> RawMaterialIssues { get; } = new();
    public List<ProductionReceipt> ProductionReceipts { get; } = new();
    public List<QcInspection> QcInspections { get; } = new();
    public List<ByProduct> ByProducts { get; } = new();
    public List<ScrapRecord> ScrapRecords { get; } = new();
    public List<Subcontractor> Subcontractors { get; } = new();
    public List<SubcontractOrder> SubcontractOrders { get; } = new();
    public List<ProductionCost> ProductionCosts { get; } = new();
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
internal sealed class FakeBomRepository : InMemoryRepository<Bom>, IBomRepository
{
    public FakeBomRepository(List<Bom> store) : base(store)
    {
    }
}

internal sealed class FakeBomLineRepository : InMemoryRepository<BomLine>, IBomLineRepository
{
    public FakeBomLineRepository(List<BomLine> store) : base(store)
    {
    }
}

internal sealed class FakeWorkCentreRepository : InMemoryRepository<WorkCentre>, IWorkCentreRepository
{
    public FakeWorkCentreRepository(List<WorkCentre> store) : base(store)
    {
    }
}

internal sealed class FakeWorkOrderRepository : InMemoryRepository<WorkOrder>, IWorkOrderRepository
{
    public FakeWorkOrderRepository(List<WorkOrder> store) : base(store)
    {
    }
}

internal sealed class FakeRawMaterialIssueRepository : InMemoryRepository<RawMaterialIssue>, IRawMaterialIssueRepository
{
    public FakeRawMaterialIssueRepository(List<RawMaterialIssue> store) : base(store)
    {
    }
}

internal sealed class FakeProductionReceiptRepository : InMemoryRepository<ProductionReceipt>, IProductionReceiptRepository
{
    public FakeProductionReceiptRepository(List<ProductionReceipt> store) : base(store)
    {
    }
}

internal sealed class FakeQcInspectionRepository : InMemoryRepository<QcInspection>, IQcInspectionRepository
{
    public FakeQcInspectionRepository(List<QcInspection> store) : base(store)
    {
    }
}

internal sealed class FakeByProductRepository : InMemoryRepository<ByProduct>, IByProductRepository
{
    public FakeByProductRepository(List<ByProduct> store) : base(store)
    {
    }
}

internal sealed class FakeScrapRecordRepository : InMemoryRepository<ScrapRecord>, IScrapRecordRepository
{
    public FakeScrapRecordRepository(List<ScrapRecord> store) : base(store)
    {
    }
}

internal sealed class FakeSubcontractorRepository : InMemoryRepository<Subcontractor>, ISubcontractorRepository
{
    public FakeSubcontractorRepository(List<Subcontractor> store) : base(store)
    {
    }
}

internal sealed class FakeSubcontractOrderRepository : InMemoryRepository<SubcontractOrder>, ISubcontractOrderRepository
{
    public FakeSubcontractOrderRepository(List<SubcontractOrder> store) : base(store)
    {
    }
}

internal sealed class FakeProductionCostRepository : InMemoryRepository<ProductionCost>, IProductionCostRepository
{
    public FakeProductionCostRepository(List<ProductionCost> store) : base(store)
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
