using System.Linq.Expressions;
using Anaya.Inventory.Application;
using Anaya.Inventory.Application.Commands.Adjustments;
using Anaya.Inventory.Application.Commands.Allocations;
using Anaya.Inventory.Application.Commands.Batches;
using Anaya.Inventory.Application.Commands.CycleCounts;
using Anaya.Inventory.Application.Commands.ReasonCodes;
using Anaya.Inventory.Application.Commands.Reservations;
using Anaya.Inventory.Application.Commands.Stock;
using Anaya.Inventory.Application.Consumers;
using Anaya.Inventory.Application.Queries.Adjustments;
using Anaya.Inventory.Application.Queries.Allocations;
using Anaya.Inventory.Application.Queries.Balances;
using Anaya.Inventory.Application.Queries.Batches;
using Anaya.Inventory.Application.Queries.CycleCounts;
using Anaya.Inventory.Application.Queries.Ledger;
using Anaya.Inventory.Application.Queries.ReasonCodes;
using Anaya.Inventory.Application.Queries.Reconciliation;
using Anaya.Inventory.Application.Queries.Reservations;
using Anaya.Inventory.Application.Repositories;
using Anaya.Inventory.Application.Services;
using Anaya.Inventory.Domain;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentAssertions;
using Xunit;

namespace Anaya.Inventory.Tests;

/// <summary>
/// Handler tests for the Inventory service, against hand-written in-memory
/// fake repositories — no Moq, no database. The ValidationBehavior pipeline
/// is NOT exercised here (see ValidatorTests); these tests prove handler
/// logic: ATP guards, wrong-state transitions, over-reservation and
/// over-issue caps, idempotency replays, and that every outbox write
/// forwards the entity's real id (the Catalog v1 Guid.Empty bug must not
/// recur).
///
/// VERIFIED handler surface (read from Anaya.Inventory.Application on
/// 2026-12-04 — commands wrap *Request records; handlers take aggregate
/// repository interfaces, never DbSets; StockPostingService is the one place
/// that writes stock):
///   Commands (28): CreateBatch, UpdateBatchStatus, DeleteBatch;
///     CreateReservation, ReleaseReservation, ConsumeReservation,
///     ExpireReservations; CreateAllocation, ApproveAllocation,
///     CompleteAllocation, CancelAllocation; CreateAdjustment,
///     SubmitAdjustmentForApproval, ApproveAdjustment, RejectAdjustment,
///     PostAdjustment; CreateCycleCount, StartCycleCount, AddCycleCountLine,
///     CompleteCycleCount, PostCycleCount; CreateReasonCode,
///     UpdateReasonCode, DeleteReasonCode; TransferStock, QuarantineStock,
///     ReleaseQuarantine, DisposeQuarantinedStock.
///   Queries (19, incl. ReconcileStock leg reconciliation S-E1.9): GetBatchById, ListBatches; GetLedgerEntryById,
///     ListLedgerEntries; GetStockBalance, GetAvailableToPromise,
///     ListStockBalances; GetReservationById, ListReservations;
///     GetAllocationById, ListAllocations; GetAdjustmentById,
///     ListAdjustments; GetCycleCountById, ListCycleCounts,
///     ListCycleCountLines; GetReasonCodeById, ListReasonCodes.
///   Consumers (16): ProcurementGoodsReceived, ProductionReceiptPosted,
///     ProductionRawMaterialIssued, plus integration-pass legs L1–L13
///     (POS sale/void, order confirm/cancel/dispatch, returns
///     received/restocked/disposed/exchanged/refunded, supplier-return
///     completed, warehouse transfer dispatched/received) — idempotent via
///     IInboxStore; tenant and store both come from the event (Production
///     puts the work order's store on its events — store_id on
///     work_orders, added 2026-12-04, which closed the store gap the D+A
///     agent had flagged; L4/L5 recover the store from the reservation).
///   Outbox events (8, Shared.Contracts): InventoryStockReceived (per GRN
///     line / production receipt, aggregate "InventoryLedger"),
///     InventoryStockAdjusted (adjustment post + cycle-count post,
///     aggregate "StockAdjustment" / "CycleCount"),
///     InventoryReservationCreated / Released / Consumed (aggregate
///     "StockReservation"), InventoryTransferCompleted (transfer + allocation
///     completion, aggregate "StockBalance" / "StockAllocation"),
///     InventoryStockQuarantined / InventoryQuarantineReleased (aggregate
///     "StockBalance"). Batch, reason-code and allocation creates are silent.
///   Two in-memory-only caveats, both documented where they bite:
///   (a) StockBalance.AvailableQty and CycleCountLine.VarianceQty are
///     database-generated columns — in memory they stay 0. Tests assert
///     balance.Available() / computed variance instead; the columns
///     themselves are proven by the database-gated tests.
///   (b) Handlers mutate entities in memory before a failure return, and
///     the fake unit of work has no transaction to roll that back — so a
///     test must NOT assert an entity's status after a failed handler call.
///     It asserts the failure result and that no rows were written instead.
/// </summary>
public sealed class HandlerTests
{
    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.UtcNow);

    // ------------------------------------------------------------------
    // Batches.
    // ------------------------------------------------------------------

    [Fact]
    public async Task CreateBatch_Succeeds_NoOutboxEvent()
    {
        var world = new World();
        var skuId = Guid.NewGuid();

        var result = await world.CreateBatchHandler().Handle(
            new CreateBatchCommand(new CreateBatchRequest(skuId, "B-001", null, null)),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.SkuId.Should().Be(skuId);
        result.Value.BatchCode.Should().Be("B-001");
        result.Value.Status.Should().Be(Batch.Active);
        world.Outbox.Written.Should().BeEmpty();
        world.Uow.SaveChangesCalls.Should().Be(1);
    }

    [Fact]
    public async Task CreateBatch_DuplicateCodeForSameSku_ReturnsConflict_DifferentSku_Succeeds()
    {
        var world = new World();
        var skuId = Guid.NewGuid();
        world.SeedBatch(skuId, "B-001");

        var duplicate = await world.CreateBatchHandler().Handle(
            new CreateBatchCommand(new CreateBatchRequest(skuId, "B-001", null, null)),
            CancellationToken.None);
        duplicate.IsFailure.Should().BeTrue();
        duplicate.Error!.Code.Should().Be("conflict");

        var otherSku = await world.CreateBatchHandler().Handle(
            new CreateBatchCommand(new CreateBatchRequest(Guid.NewGuid(), "B-001", null, null)),
            CancellationToken.None);
        otherSku.IsSuccess.Should().BeTrue();
    }

    [Fact]
    public async Task UpdateBatchStatus_ToExpired_Succeeds()
    {
        var world = new World();
        var batch = world.SeedBatch(Guid.NewGuid(), "B-001");

        var result = await world.UpdateBatchStatusHandler().Handle(
            new UpdateBatchStatusCommand(batch.Id, new UpdateBatchStatusRequest(Batch.Expired)),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(Batch.Expired);
    }

    [Fact]
    public async Task UpdateBatchStatus_UnknownBatch_ReturnsNotFound_AndTerminalBatch_ReturnsValidation()
    {
        var world = new World();

        var unknown = await world.UpdateBatchStatusHandler().Handle(
            new UpdateBatchStatusCommand(Guid.NewGuid(), new UpdateBatchStatusRequest(Batch.Expired)),
            CancellationToken.None);
        unknown.IsFailure.Should().BeTrue();
        unknown.Error!.Code.Should().Be("not_found");

        var batch = world.SeedBatch(Guid.NewGuid(), "B-001");
        batch.MarkStatus(Batch.Recalled).IsSuccess.Should().BeTrue();
        var terminal = await world.UpdateBatchStatusHandler().Handle(
            new UpdateBatchStatusCommand(batch.Id, new UpdateBatchStatusRequest(Batch.Expired)),
            CancellationToken.None);
        terminal.IsFailure.Should().BeTrue();
        terminal.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task DeleteBatch_Unused_Succeeds_Used_ReturnsConflict()
    {
        var world = new World();
        var skuId = Guid.NewGuid();
        var free = world.SeedBatch(skuId, "B-FREE");
        var used = world.SeedBatch(skuId, "B-USED");
        world.SeedLedgerRow(skuId, Guid.NewGuid(), "GRN", Guid.NewGuid(), null,
            InventoryLedger.In, 5m, used.Id);

        var deleted = await world.DeleteBatchHandler().Handle(
            new DeleteBatchCommand(free.Id), CancellationToken.None);
        deleted.IsSuccess.Should().BeTrue();
        world.Db.Batches.Should().NotContain(b => b.Id == free.Id);

        var blocked = await world.DeleteBatchHandler().Handle(
            new DeleteBatchCommand(used.Id), CancellationToken.None);
        blocked.IsFailure.Should().BeTrue();
        blocked.Error!.Code.Should().Be("conflict");

        var unknown = await world.DeleteBatchHandler().Handle(
            new DeleteBatchCommand(Guid.NewGuid()), CancellationToken.None);
        unknown.IsFailure.Should().BeTrue();
        unknown.Error!.Code.Should().Be("not_found");
    }

    // ------------------------------------------------------------------
    // Reservations.
    // ------------------------------------------------------------------

    [Fact]
    public async Task CreateReservation_Succeeds_ReservesStock_AndOutboxCarriesReservationId()
    {
        var world = new World();
        var (skuId, storeId) = world.SeedStock(28m);
        var sourceId = Guid.NewGuid();

        var result = await world.CreateReservationHandler().Handle(
            new CreateReservationCommand(new CreateReservationRequest(skuId, storeId,
                StockReservation.Pos, sourceId, 5m, null)),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(StockReservation.Active);
        world.Balance(skuId, storeId).ReservedQty.Should().Be(5m);
        world.Balance(skuId, storeId).Available().Should().Be(23m);

        world.Outbox.Written.Should().ContainSingle();
        var (aggregateType, aggregateId, eventType, payload) = world.Outbox.Written[0];
        aggregateType.Should().Be("StockReservation");
        aggregateId.Should().Be(result.Value.Id);
        eventType.Should().Be(nameof(InventoryReservationCreated));
        ((InventoryReservationCreated)payload).ReservationId.Should().Be(result.Value.Id);
        ((InventoryReservationCreated)payload).Qty.Should().Be(5m);
    }

    [Fact]
    public async Task CreateReservation_OverAvailable_ReturnsValidation_NoRowWritten()
    {
        var world = new World();
        var (skuId, storeId) = world.SeedStock(10m);

        var result = await world.CreateReservationHandler().Handle(
            new CreateReservationCommand(new CreateReservationRequest(skuId, storeId,
                StockReservation.Pos, Guid.NewGuid(), 11m, null)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        world.Db.Reservations.Should().BeEmpty();
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task ReleaseReservation_Succeeds_LiftsHold_AndEmitsReleased()
    {
        var world = new World();
        var (skuId, storeId) = world.SeedStock(10m);
        var reservation = await world.SeedReservationAsync(skuId, storeId, 4m);

        var result = await world.ReleaseReservationHandler().Handle(
            new ReleaseReservationCommand(reservation.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(StockReservation.Released);
        world.Balance(skuId, storeId).ReservedQty.Should().Be(0m);
        world.Balance(skuId, storeId).Available().Should().Be(10m);
        // Seeding emitted Created; the release adds Released.
        world.Outbox.Written.Should().HaveCount(2);
        world.Outbox.Written[1].EventType.Should().Be(nameof(InventoryReservationReleased));
    }

    [Fact]
    public async Task ReleaseReservation_Unknown_ReturnsNotFound_AndReleasedTwice_ReturnsValidation()
    {
        var world = new World();

        var unknown = await world.ReleaseReservationHandler().Handle(
            new ReleaseReservationCommand(Guid.NewGuid()), CancellationToken.None);
        unknown.IsFailure.Should().BeTrue();
        unknown.Error!.Code.Should().Be("not_found");

        var (skuId, storeId) = world.SeedStock(10m);
        var reservation = await world.SeedReservationAsync(skuId, storeId, 2m);
        await world.ReleaseReservationHandler().Handle(
            new ReleaseReservationCommand(reservation.Id), CancellationToken.None);
        var twice = await world.ReleaseReservationHandler().Handle(
            new ReleaseReservationCommand(reservation.Id), CancellationToken.None);
        twice.IsFailure.Should().BeTrue();
        twice.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task ConsumeReservation_Succeeds_WritesOutLedgerRow_AndEmitsConsumed()
    {
        var world = new World();
        var (skuId, storeId) = world.SeedStock(10m);
        var sourceId = Guid.NewGuid();
        var reservation = await world.SeedReservationAsync(skuId, storeId, 4m,
            StockReservation.Pos, sourceId);

        var result = await world.ConsumeReservationHandler().Handle(
            new ConsumeReservationCommand(reservation.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(StockReservation.Consumed);
        var balance = world.Balance(skuId, storeId);
        balance.ReservedQty.Should().Be(0m);
        balance.PhysicalQty.Should().Be(6m);

        var row = world.Db.Ledger.Should().ContainSingle(
            l => l.MovementType == InventoryLedger.Out).Subject;
        row.DocumentType.Should().Be(StockReservation.Pos);
        row.DocumentId.Should().Be(sourceId);
        row.Qty.Should().Be(4m);

        world.Outbox.Written.Should().ContainSingle(
            w => w.EventType == nameof(InventoryReservationConsumed));
        world.Outbox.Written.Should().HaveCount(2); // created + consumed
    }

    [Fact]
    public async Task ConsumeReservation_Unknown_ReturnsNotFound_AndConsumedTwice_ReturnsValidation()
    {
        var world = new World();

        var unknown = await world.ConsumeReservationHandler().Handle(
            new ConsumeReservationCommand(Guid.NewGuid()), CancellationToken.None);
        unknown.IsFailure.Should().BeTrue();
        unknown.Error!.Code.Should().Be("not_found");

        var (skuId, storeId) = world.SeedStock(10m);
        var reservation = await world.SeedReservationAsync(skuId, storeId, 2m);
        await world.ConsumeReservationHandler().Handle(
            new ConsumeReservationCommand(reservation.Id), CancellationToken.None);
        var twice = await world.ConsumeReservationHandler().Handle(
            new ConsumeReservationCommand(reservation.Id), CancellationToken.None);
        twice.IsFailure.Should().BeTrue();
        twice.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task ConsumeReservation_NoBalance_ReturnsNotFound()
    {
        // A reservation seeded directly (no balance row) — the handler cannot
        // lift a hold that has no balance behind it.
        var world = new World();
        var reservation = StockReservation.Create(Guid.NewGuid(), Guid.NewGuid(),
            StockReservation.Pos, Guid.NewGuid(), 2m, null).Value!;
        world.Db.Reservations.Add(reservation);

        var result = await world.ConsumeReservationHandler().Handle(
            new ConsumeReservationCommand(reservation.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task ExpireReservations_ExpiresDue_ReleasesHold_ReturnsCount()
    {
        var world = new World();
        var (skuId, storeId) = world.SeedStock(10m);
        var due = await world.SeedReservationAsync(skuId, storeId, 3m);
        world.SetReservationExpiry(due, DateTimeOffset.UtcNow.AddMinutes(-5));
        var live = await world.SeedReservationAsync(skuId, storeId, 2m,
            StockReservation.Pos, Guid.NewGuid(), DateTimeOffset.UtcNow.AddHours(2));

        var result = await world.ExpireReservationsHandler().Handle(
            new ExpireReservationsCommand(), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value.Should().Be(1);
        // due/live are response snapshots from seeding; assert the entities.
        world.Db.Reservations.Single(r => r.Id == due.Id).Status
            .Should().Be(StockReservation.Expired);
        world.Db.Reservations.Single(r => r.Id == live.Id).Status
            .Should().Be(StockReservation.Active);
        world.Balance(skuId, storeId).ReservedQty.Should().Be(2m);
        world.Outbox.Written.Should().ContainSingle(
            w => w.EventType == nameof(InventoryReservationReleased));
        world.Uow.SaveChangesCalls.Should().BeGreaterThan(0);
    }

    [Fact]
    public async Task ExpireReservations_NoneDue_ReturnsZero_AndDoesNotSave()
    {
        var world = new World();
        var (skuId, storeId) = world.SeedStock(10m);
        await world.SeedReservationAsync(skuId, storeId, 2m,
            StockReservation.Pos, Guid.NewGuid(), DateTimeOffset.UtcNow.AddHours(2));
        var savesBefore = world.Uow.SaveChangesCalls;

        var result = await world.ExpireReservationsHandler().Handle(
            new ExpireReservationsCommand(), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value.Should().Be(0);
        world.Outbox.Written.Should().BeEmpty();
        world.Uow.SaveChangesCalls.Should().Be(savesBefore);
    }

    // ------------------------------------------------------------------
    // Allocations.
    // ------------------------------------------------------------------

    [Fact]
    public async Task CreateAllocation_Succeeds_Draft_NoHold_NoEvent()
    {
        var world = new World();
        var (skuId, fromStore) = world.SeedStock(10m);
        var toStore = Guid.NewGuid();

        var result = await world.CreateAllocationHandler().Handle(
            new CreateAllocationCommand(new CreateAllocationRequest(skuId, fromStore,
                toStore, "B2B", 4m, "ATP-04")),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(StockAllocation.Draft);
        world.Balance(skuId, fromStore).AllocatedQty.Should().Be(0m);
        world.Balance(skuId, fromStore).Available().Should().Be(10m);
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task CreateAllocation_OverAvailable_ReturnsValidation_AndSameStore_ReturnsValidation()
    {
        var world = new World();
        var (skuId, fromStore) = world.SeedStock(10m);

        var over = await world.CreateAllocationHandler().Handle(
            new CreateAllocationCommand(new CreateAllocationRequest(skuId, fromStore,
                Guid.NewGuid(), null, 11m, null)),
            CancellationToken.None);
        over.IsFailure.Should().BeTrue();
        over.Error!.Code.Should().Be("validation");
        world.Db.Allocations.Should().BeEmpty();

        var sameStore = await world.CreateAllocationHandler().Handle(
            new CreateAllocationCommand(new CreateAllocationRequest(skuId, fromStore,
                fromStore, null, 1m, null)),
            CancellationToken.None);
        sameStore.IsFailure.Should().BeTrue();
    }

    [Fact]
    public async Task ApproveAllocation_CommitsHold()
    {
        var world = new World();
        var (skuId, fromStore) = world.SeedStock(10m);
        var allocation = await world.SeedAllocationAsync(skuId, fromStore, Guid.NewGuid(), 4m);

        var result = await world.ApproveAllocationHandler().Handle(
            new ApproveAllocationCommand(allocation.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(StockAllocation.Approved);
        world.Balance(skuId, fromStore).AllocatedQty.Should().Be(4m);
        world.Balance(skuId, fromStore).Available().Should().Be(6m);

        var twice = await world.ApproveAllocationHandler().Handle(
            new ApproveAllocationCommand(allocation.Id), CancellationToken.None);
        twice.IsFailure.Should().BeTrue();
        twice.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task CompleteAllocation_DispatchesIntoInTransit_NotSellableAtDestination()
    {
        // Slice 8 (S-E8.1/S-E8.2): complete = dispatch. Destination physical
        // and ATP stay 0; qty sits in in-transit until receipt confirmation.
        var world = new World();
        var (skuId, fromStore) = world.SeedStock(10m);
        var toStore = Guid.NewGuid();
        var allocation = await world.SeedApprovedAllocationAsync(skuId, fromStore, toStore, 4m);

        var result = await world.CompleteAllocationHandler().Handle(
            new CompleteAllocationCommand(allocation.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        result.Value!.Status.Should().Be(StockAllocation.Dispatched);
        world.Balance(skuId, fromStore).AllocatedQty.Should().Be(0m);
        world.Balance(skuId, fromStore).PhysicalQty.Should().Be(6m);
        world.Balance(skuId, toStore).PhysicalQty.Should().Be(0m);
        world.Balance(skuId, toStore).InTransitQty.Should().Be(4m);
        world.Balance(skuId, toStore).Available().Should().Be(0m);
        world.Db.Ledger.Should().ContainSingle(l => l.MovementType == InventoryLedger.TransferOut);
        world.Db.Ledger.Should().NotContain(l => l.MovementType == InventoryLedger.TransferIn);
        world.Outbox.Written.Should().NotContain(w => w.EventType == nameof(InventoryTransferCompleted));
    }

    [Fact]
    public async Task CompleteAllocation_ChannelEarmark_ReturnsValidation_AndDraft_ReturnsValidation()
    {
        var world = new World();
        var (skuId, fromStore) = world.SeedStock(10m);
        var earmark = await world.SeedApprovedAllocationAsync(skuId, fromStore, null, 2m);

        var earmarkResult = await world.CompleteAllocationHandler().Handle(
            new CompleteAllocationCommand(earmark.Id), CancellationToken.None);
        earmarkResult.IsFailure.Should().BeTrue();
        earmarkResult.Error!.Code.Should().Be("validation");

        var draft = await world.SeedAllocationAsync(skuId, fromStore, Guid.NewGuid(), 2m);
        var draftResult = await world.CompleteAllocationHandler().Handle(
            new CompleteAllocationCommand(draft.Id), CancellationToken.None);
        draftResult.IsFailure.Should().BeTrue();
        draftResult.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task CancelAllocation_FromDraft_NoHoldReleased_AndFromApproved_ReleasesHold()
    {
        var world = new World();
        var (skuId, fromStore) = world.SeedStock(10m);

        var draft = await world.SeedAllocationAsync(skuId, fromStore, Guid.NewGuid(), 2m);
        var cancelledDraft = await world.CancelAllocationHandler().Handle(
            new CancelAllocationCommand(draft.Id), CancellationToken.None);
        cancelledDraft.IsSuccess.Should().BeTrue();
        cancelledDraft.Value!.Status.Should().Be(StockAllocation.Cancelled);
        world.Balance(skuId, fromStore).AllocatedQty.Should().Be(0m);

        var approved = await world.SeedApprovedAllocationAsync(skuId, fromStore, Guid.NewGuid(), 3m);
        world.Balance(skuId, fromStore).AllocatedQty.Should().Be(3m);
        var cancelledApproved = await world.CancelAllocationHandler().Handle(
            new CancelAllocationCommand(approved.Id), CancellationToken.None);
        cancelledApproved.IsSuccess.Should().BeTrue();
        world.Balance(skuId, fromStore).AllocatedQty.Should().Be(0m);

        var again = await world.CancelAllocationHandler().Handle(
            new CancelAllocationCommand(approved.Id), CancellationToken.None);
        again.IsFailure.Should().BeTrue();
        again.Error!.Code.Should().Be("validation");
    }

    // ------------------------------------------------------------------
    // Stock: transfer and quarantine.
    // ------------------------------------------------------------------

    [Fact]
    public async Task TransferStock_Succeeds_TwoLedgerRows_AndEmitsTransferCompleted()
    {
        var world = new World();
        var (skuId, fromStore) = world.SeedStock(10m);
        var toStore = Guid.NewGuid();

        var result = await world.TransferStockHandler().Handle(
            new TransferStockCommand(new TransferStockRequest(fromStore, toStore, skuId, 4m, null, null)),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Qty.Should().Be(4m);
        result.Value.FromStoreId.Should().Be(fromStore);
        result.Value.ToStoreId.Should().Be(toStore);
        world.Balance(skuId, fromStore).PhysicalQty.Should().Be(6m);
        world.Balance(skuId, toStore).PhysicalQty.Should().Be(4m);

        var outRow = world.Db.Ledger.Should().ContainSingle(
            l => l.MovementType == InventoryLedger.TransferOut).Subject;
        var inRow = world.Db.Ledger.Should().ContainSingle(
            l => l.MovementType == InventoryLedger.TransferIn).Subject;
        outRow.DocumentId.Should().Be(inRow.DocumentId);
        result.Value.OutLedgerId.Should().Be(outRow.Id);
        result.Value.InLedgerId.Should().Be(inRow.Id);

        world.Outbox.Written.Should().ContainSingle();
        world.Outbox.Written[0].EventType.Should().Be(nameof(InventoryTransferCompleted));
        world.Outbox.Written[0].AggregateType.Should().Be("StockBalance");
    }

    [Fact]
    public async Task TransferStock_OverAvailable_ReturnsValidation_NothingSaved()
    {
        var world = new World();
        var (skuId, fromStore) = world.SeedStock(10m);

        var result = await world.TransferStockHandler().Handle(
            new TransferStockCommand(new TransferStockRequest(fromStore, Guid.NewGuid(), skuId, 11m, null, null)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        // No transfer rows (the seed stock's SEED row is already in the ledger).
        world.Db.Ledger.Should().NotContain(l => l.DocumentType == "TRANSFER");
        world.Outbox.Written.Should().BeEmpty();
        world.Balance(skuId, fromStore).PhysicalQty.Should().Be(10m);
    }

    [Fact]
    public async Task TransferStock_IdempotencyKey_Replay_ReturnsOriginal_NoSecondMovement()
    {
        var world = new World();
        var (skuId, fromStore) = world.SeedStock(10m);
        var toStore = Guid.NewGuid();

        var first = await world.TransferStockHandler().Handle(
            new TransferStockCommand(new TransferStockRequest(fromStore, toStore, skuId, 4m, null, "key-1")),
            CancellationToken.None);
        first.IsSuccess.Should().BeTrue();

        var replay = await world.TransferStockHandler().Handle(
            new TransferStockCommand(new TransferStockRequest(fromStore, toStore, skuId, 4m, null, "key-1")),
            CancellationToken.None);
        replay.IsSuccess.Should().BeTrue();
        replay.Value!.OutLedgerId.Should().Be(first.Value!.OutLedgerId);
        replay.Value.InLedgerId.Should().Be(first.Value!.InLedgerId);

        // Exactly the two transfer rows — the replay moved nothing again
        // (the seed stock's SEED row is the third ledger row).
        world.Db.Ledger.Count(l => l.DocumentType == "TRANSFER").Should().Be(2);
        world.Balance(skuId, fromStore).PhysicalQty.Should().Be(6m);
        world.Balance(skuId, toStore).PhysicalQty.Should().Be(4m);
        world.Outbox.Written.Should().ContainSingle();
    }

    [Fact]
    public async Task QuarantineStock_Succeeds_NoLedgerRow_EmitsQuarantined()
    {
        var world = new World();
        var (skuId, storeId) = world.SeedStock(10m);
        world.SeedReasonCode("RC-DMG-01", ReasonCode.Damage);

        var result = await world.QuarantineStockHandler().Handle(
            new QuarantineStockCommand(new QuarantineStockRequest(skuId, storeId, 2m, "RC-DMG-01", null)),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        world.Balance(skuId, storeId).QuarantinedQty.Should().Be(2m);
        world.Balance(skuId, storeId).Available().Should().Be(8m);
        world.Db.Ledger.Should().BeEmpty(); // a hold, not a movement
        world.Outbox.Written.Should().ContainSingle();
        world.Outbox.Written[0].EventType.Should().Be(nameof(InventoryStockQuarantined));
    }

    [Fact]
    public async Task QuarantineStock_UnknownReasonCode_ReturnsValidation_AndOverAvailable_ReturnsValidation()
    {
        var world = new World();
        var (skuId, storeId) = world.SeedStock(10m);

        var unknownReason = await world.QuarantineStockHandler().Handle(
            new QuarantineStockCommand(new QuarantineStockRequest(skuId, storeId, 1m, "NOPE", null)),
            CancellationToken.None);
        unknownReason.IsFailure.Should().BeTrue();
        unknownReason.Error!.Code.Should().Be("validation");

        var over = await world.QuarantineStockHandler().Handle(
            new QuarantineStockCommand(new QuarantineStockRequest(skuId, storeId, 11m, null, null)),
            CancellationToken.None);
        over.IsFailure.Should().BeTrue();
        over.Error!.Code.Should().Be("validation");
        world.Balance(skuId, storeId).QuarantinedQty.Should().Be(0m);
    }

    [Fact]
    public async Task ReleaseQuarantine_Succeeds_EmitsReleased()
    {
        var world = new World();
        var (skuId, storeId) = world.SeedStock(10m);
        await world.QuarantineStockHandler().Handle(
            new QuarantineStockCommand(new QuarantineStockRequest(skuId, storeId, 3m, null, null)),
            CancellationToken.None);

        var result = await world.ReleaseQuarantineHandler().Handle(
            new ReleaseQuarantineCommand(new ReleaseQuarantineRequest(skuId, storeId, 3m)),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        world.Balance(skuId, storeId).QuarantinedQty.Should().Be(0m);
        world.Balance(skuId, storeId).Available().Should().Be(10m);
        world.Outbox.Written.Should().HaveCount(2); // quarantined + released
        world.Outbox.Written[1].EventType.Should().Be(nameof(InventoryQuarantineReleased));
    }

    [Fact]
    public async Task ReleaseQuarantine_NoBalance_ReturnsNotFound_AndOverQuarantined_ReturnsValidation()
    {
        var world = new World();
        var skuId = Guid.NewGuid();
        var storeId = Guid.NewGuid();

        var noBalance = await world.ReleaseQuarantineHandler().Handle(
            new ReleaseQuarantineCommand(new ReleaseQuarantineRequest(skuId, storeId, 1m)),
            CancellationToken.None);
        noBalance.IsFailure.Should().BeTrue();
        noBalance.Error!.Code.Should().Be("not_found");

        world.SeedStock(10m, skuId, storeId);
        await world.QuarantineStockHandler().Handle(
            new QuarantineStockCommand(new QuarantineStockRequest(skuId, storeId, 2m, null, null)),
            CancellationToken.None);
        var over = await world.ReleaseQuarantineHandler().Handle(
            new ReleaseQuarantineCommand(new ReleaseQuarantineRequest(skuId, storeId, 3m)),
            CancellationToken.None);
        over.IsFailure.Should().BeTrue();
        over.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task DisposeQuarantinedStock_Succeeds_WritesOutRow_EmitsReleased()
    {
        var world = new World();
        var (skuId, storeId) = world.SeedStock(10m);
        world.SeedReasonCode("RC-DMG-01", ReasonCode.Damage);
        await world.QuarantineStockHandler().Handle(
            new QuarantineStockCommand(new QuarantineStockRequest(skuId, storeId, 3m, "RC-DMG-01", null)),
            CancellationToken.None);

        var result = await world.DisposeQuarantinedStockHandler().Handle(
            new DisposeQuarantinedStockCommand(new DisposeQuarantinedStockRequest(skuId, storeId, 3m, "RC-DMG-01")),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        world.Balance(skuId, storeId).QuarantinedQty.Should().Be(0m);
        world.Balance(skuId, storeId).PhysicalQty.Should().Be(7m);
        var row = world.Db.Ledger.Should().ContainSingle().Subject;
        row.MovementType.Should().Be(InventoryLedger.Out);
        row.DocumentType.Should().Be("QUARANTINE_DISPOSAL");
        world.Outbox.Written.Should().HaveCount(2); // quarantined + released
        world.Outbox.Written[1].EventType.Should().Be(nameof(InventoryQuarantineReleased));
    }

    [Fact]
    public async Task DisposeQuarantinedStock_UnknownReasonCode_ReturnsValidation()
    {
        var world = new World();
        var (skuId, storeId) = world.SeedStock(10m);

        var result = await world.DisposeQuarantinedStockHandler().Handle(
            new DisposeQuarantinedStockCommand(new DisposeQuarantinedStockRequest(skuId, storeId, 1m, "NOPE")),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    // ------------------------------------------------------------------
    // Adjustments.
    // ------------------------------------------------------------------

    [Fact]
    public async Task CreateAdjustment_Succeeds_Draft()
    {
        var world = new World();
        world.SeedReasonCode("RC-ADJ-01", ReasonCode.Adjustment);
        var skuId = Guid.NewGuid();
        var storeId = Guid.NewGuid();

        var result = await world.CreateAdjustmentHandler().Handle(
            new CreateAdjustmentCommand(new CreateAdjustmentRequest(skuId, storeId, -2m, "RC-ADJ-01")),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(StockAdjustment.Draft);
        result.Value.QtyDelta.Should().Be(-2m);
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task CreateAdjustment_UnknownOrWrongCategoryReasonCode_ReturnsValidation()
    {
        var world = new World();
        world.SeedReasonCode("RC-RET-01", ReasonCode.Return);
        var skuId = Guid.NewGuid();
        var storeId = Guid.NewGuid();

        var unknown = await world.CreateAdjustmentHandler().Handle(
            new CreateAdjustmentCommand(new CreateAdjustmentRequest(skuId, storeId, 1m, "NOPE")),
            CancellationToken.None);
        unknown.IsFailure.Should().BeTrue();
        unknown.Error!.Code.Should().Be("validation");

        var wrongCategory = await world.CreateAdjustmentHandler().Handle(
            new CreateAdjustmentCommand(new CreateAdjustmentRequest(skuId, storeId, 1m, "RC-RET-01")),
            CancellationToken.None);
        wrongCategory.IsFailure.Should().BeTrue();
        wrongCategory.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task PostAdjustment_Succeeds_MovesBalance_EmitsAdjusted()
    {
        var world = new World();
        var (skuId, storeId) = world.SeedStock(10m);
        var adjustment = await world.SeedApprovedAdjustmentAsync(skuId, storeId, -2m);

        var result = await world.PostAdjustmentHandler().Handle(
            new PostAdjustmentCommand(adjustment.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(StockAdjustment.Posted);
        world.Balance(skuId, storeId).PhysicalQty.Should().Be(8m);
        var row = world.Db.Ledger.Should().ContainSingle().Subject;
        row.MovementType.Should().Be(InventoryLedger.Adjustment);
        row.DocumentType.Should().Be("ADJUSTMENT");
        row.Qty.Should().Be(2m); // the ledger row carries |delta|

        world.Outbox.Written.Should().ContainSingle();
        var (aggregateType, aggregateId, eventType, payload) = world.Outbox.Written[0];
        aggregateType.Should().Be("StockAdjustment");
        aggregateId.Should().Be(adjustment.Id);
        eventType.Should().Be(nameof(InventoryStockAdjusted));
        ((InventoryStockAdjusted)payload).QtyDelta.Should().Be(-2m);
        ((InventoryStockAdjusted)payload).AdjustmentId.Should().Be(adjustment.Id);
    }

    [Fact]
    public async Task PostAdjustment_NegativeBelowZero_ReturnsValidation_NothingSaved()
    {
        var world = new World();
        var (skuId, storeId) = world.SeedStock(10m);
        var adjustment = await world.SeedApprovedAdjustmentAsync(skuId, storeId, -11m);

        var result = await world.PostAdjustmentHandler().Handle(
            new PostAdjustmentCommand(adjustment.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        world.Db.Ledger.Should().BeEmpty();
        world.Outbox.Written.Should().BeEmpty();
        world.Balance(skuId, storeId).PhysicalQty.Should().Be(10m);
    }

    [Fact]
    public async Task PostAdjustment_FromDraft_ReturnsValidation_AndUnknown_ReturnsNotFound()
    {
        var world = new World();
        world.SeedReasonCode("RC-ADJ-01", ReasonCode.Adjustment);
        var (skuId, storeId) = world.SeedStock(10m);
        var draft = (await world.CreateAdjustmentHandler().Handle(
            new CreateAdjustmentCommand(new CreateAdjustmentRequest(skuId, storeId, 1m, "RC-ADJ-01")),
            CancellationToken.None)).Value!;

        var fromDraft = await world.PostAdjustmentHandler().Handle(
            new PostAdjustmentCommand(draft.Id), CancellationToken.None);
        fromDraft.IsFailure.Should().BeTrue();
        fromDraft.Error!.Code.Should().Be("validation");

        var unknown = await world.PostAdjustmentHandler().Handle(
            new PostAdjustmentCommand(Guid.NewGuid()), CancellationToken.None);
        unknown.IsFailure.Should().BeTrue();
        unknown.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task RejectAdjustment_FromPendingApproval_Succeeds()
    {
        var world = new World();
        world.SeedReasonCode("RC-ADJ-01", ReasonCode.Adjustment);
        var (skuId, storeId) = world.SeedStock(10m);
        var adjustment = (await world.CreateAdjustmentHandler().Handle(
            new CreateAdjustmentCommand(new CreateAdjustmentRequest(skuId, storeId, 1m, "RC-ADJ-01")),
            CancellationToken.None)).Value!;
        await world.SubmitAdjustmentHandler().Handle(
            new SubmitAdjustmentForApprovalCommand(adjustment.Id), CancellationToken.None);

        var result = await world.RejectAdjustmentHandler().Handle(
            new RejectAdjustmentCommand(adjustment.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(StockAdjustment.Rejected);
    }

    // ------------------------------------------------------------------
    // Cycle counts.
    // ------------------------------------------------------------------

    [Fact]
    public async Task CreateCycleCount_Succeeds_Draft()
    {
        var world = new World();

        var result = await world.CreateCycleCountHandler().Handle(
            new CreateCycleCountCommand(new CreateCycleCountRequest(Guid.NewGuid(), Today, null)),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(CycleCount.Draft);
    }

    [Fact]
    public async Task AddCycleCountLine_Succeeds_WhileInProgress_AndDuplicateSku_ReturnsConflict()
    {
        var world = new World();
        var storeId = Guid.NewGuid();
        var count = await world.SeedInProgressCountAsync(storeId);
        var skuId = Guid.NewGuid();

        var added = await world.AddCycleCountLineHandler().Handle(
            new AddCycleCountLineCommand(count.Id, new AddCycleCountLineRequest(skuId, 10m, 9m)),
            CancellationToken.None);
        added.IsSuccess.Should().BeTrue();
        added.Value!.SystemQty.Should().Be(10m);
        added.Value.CountedQty.Should().Be(9m);

        var duplicate = await world.AddCycleCountLineHandler().Handle(
            new AddCycleCountLineCommand(count.Id, new AddCycleCountLineRequest(skuId, 10m, 10m)),
            CancellationToken.None);
        duplicate.IsFailure.Should().BeTrue();
        duplicate.Error!.Code.Should().Be("conflict");
    }

    [Fact]
    public async Task AddCycleCountLine_FromDraft_ReturnsValidation()
    {
        var world = new World();
        var count = (await world.CreateCycleCountHandler().Handle(
            new CreateCycleCountCommand(new CreateCycleCountRequest(Guid.NewGuid(), Today, null)),
            CancellationToken.None)).Value!;

        var result = await world.AddCycleCountLineHandler().Handle(
            new AddCycleCountLineCommand(count.Id, new AddCycleCountLineRequest(Guid.NewGuid(), 0m, 0m)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task PostCycleCount_AppliesVariances_EmitsAdjustedPerLine_ZeroVarianceSkipped()
    {
        var world = new World();
        var skuA = Guid.NewGuid();
        var skuB = Guid.NewGuid();
        var storeId = Guid.NewGuid();
        world.SeedStock(10m, skuA, storeId);
        world.SeedStock(5m, skuB, storeId);
        var count = await world.SeedInProgressCountAsync(storeId);
        await world.AddCycleCountLineHandler().Handle(
            new AddCycleCountLineCommand(count.Id, new AddCycleCountLineRequest(skuA, 10m, 9m)),
            CancellationToken.None);
        await world.AddCycleCountLineHandler().Handle(
            new AddCycleCountLineCommand(count.Id, new AddCycleCountLineRequest(skuB, 5m, 5m)),
            CancellationToken.None);
        await world.CompleteCycleCountHandler().Handle(
            new CompleteCycleCountCommand(count.Id), CancellationToken.None);

        var result = await world.PostCycleCountHandler().Handle(
            new PostCycleCountCommand(count.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(CycleCount.Posted);
        world.Balance(skuA, storeId).PhysicalQty.Should().Be(9m);
        world.Balance(skuB, storeId).PhysicalQty.Should().Be(5m);
        world.Db.Ledger.Should().ContainSingle(l => l.MovementType == InventoryLedger.Adjustment);
        world.Outbox.Written.Should().ContainSingle();
        var payload = (InventoryStockAdjusted)world.Outbox.Written[0].Payload;
        payload.AdjustmentId.Should().BeNull();
        payload.ReasonCode.Should().Be("CYCLE_COUNT");
        payload.QtyDelta.Should().Be(-1m);
    }

    [Fact]
    public async Task PostCycleCount_NegativeVarianceBelowZero_ReturnsValidation_NothingSaved()
    {
        var world = new World();
        var skuId = Guid.NewGuid();
        var storeId = Guid.NewGuid();
        world.SeedStock(5m, skuId, storeId);
        var count = await world.SeedInProgressCountAsync(storeId);
        await world.AddCycleCountLineHandler().Handle(
            new AddCycleCountLineCommand(count.Id, new AddCycleCountLineRequest(skuId, 10m, 0m)),
            CancellationToken.None);
        await world.CompleteCycleCountHandler().Handle(
            new CompleteCycleCountCommand(count.Id), CancellationToken.None);

        var result = await world.PostCycleCountHandler().Handle(
            new PostCycleCountCommand(count.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        world.Db.Ledger.Should().BeEmpty();
        world.Outbox.Written.Should().BeEmpty();
        world.Balance(skuId, storeId).PhysicalQty.Should().Be(5m);
    }

    [Fact]
    public async Task CompleteCycleCount_FromDraft_ReturnsValidation_AndStartTwice_ReturnsValidation()
    {
        var world = new World();
        var count = (await world.CreateCycleCountHandler().Handle(
            new CreateCycleCountCommand(new CreateCycleCountRequest(Guid.NewGuid(), Today, null)),
            CancellationToken.None)).Value!;

        var completeDraft = await world.CompleteCycleCountHandler().Handle(
            new CompleteCycleCountCommand(count.Id), CancellationToken.None);
        completeDraft.IsFailure.Should().BeTrue();
        completeDraft.Error!.Code.Should().Be("validation");

        await world.StartCycleCountHandler().Handle(
            new StartCycleCountCommand(count.Id), CancellationToken.None);
        var startTwice = await world.StartCycleCountHandler().Handle(
            new StartCycleCountCommand(count.Id), CancellationToken.None);
        startTwice.IsFailure.Should().BeTrue();
        startTwice.Error!.Code.Should().Be("validation");
    }

    // ------------------------------------------------------------------
    // Reason codes.
    // ------------------------------------------------------------------

    [Fact]
    public async Task CreateReasonCode_Succeeds_AndDuplicate_ReturnsConflict()
    {
        var world = new World();

        var created = await world.CreateReasonCodeHandler().Handle(
            new CreateReasonCodeCommand(new CreateReasonCodeRequest("RC-001", ReasonCode.Adjustment, "dmg")),
            CancellationToken.None);
        created.IsSuccess.Should().BeTrue();
        created.Value!.Code.Should().Be("RC-001");

        var duplicate = await world.CreateReasonCodeHandler().Handle(
            new CreateReasonCodeCommand(new CreateReasonCodeRequest("RC-001", ReasonCode.Return, null)),
            CancellationToken.None);
        duplicate.IsFailure.Should().BeTrue();
        duplicate.Error!.Code.Should().Be("conflict");
    }

    [Fact]
    public async Task UpdateReasonCode_ChangesDescriptionOnly_AndUnknown_ReturnsNotFound()
    {
        var world = new World();
        var reason = world.SeedReasonCode("RC-001", ReasonCode.Adjustment, "old");

        var updated = await world.UpdateReasonCodeHandler().Handle(
            new UpdateReasonCodeCommand(reason.Id, new UpdateReasonCodeRequest("new")),
            CancellationToken.None);
        updated.IsSuccess.Should().BeTrue();
        updated.Value!.Description.Should().Be("new");
        updated.Value.Code.Should().Be("RC-001");
        updated.Value.Category.Should().Be(ReasonCode.Adjustment);

        var unknown = await world.UpdateReasonCodeHandler().Handle(
            new UpdateReasonCodeCommand(Guid.NewGuid(), new UpdateReasonCodeRequest("x")),
            CancellationToken.None);
        unknown.IsFailure.Should().BeTrue();
        unknown.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task DeleteReasonCode_Unused_Succeeds_UsedByAdjustment_ReturnsConflict()
    {
        var world = new World();
        var free = world.SeedReasonCode("RC-FREE", ReasonCode.Adjustment);
        var used = world.SeedReasonCode("RC-USED", ReasonCode.Adjustment);
        var skuId = Guid.NewGuid();
        var storeId = Guid.NewGuid();
        await world.CreateAdjustmentHandler().Handle(
            new CreateAdjustmentCommand(new CreateAdjustmentRequest(skuId, storeId, 1m, "RC-USED")),
            CancellationToken.None);

        var deleted = await world.DeleteReasonCodeHandler().Handle(
            new DeleteReasonCodeCommand(free.Id), CancellationToken.None);
        deleted.IsSuccess.Should().BeTrue();

        var blocked = await world.DeleteReasonCodeHandler().Handle(
            new DeleteReasonCodeCommand(used.Id), CancellationToken.None);
        blocked.IsFailure.Should().BeTrue();
        blocked.Error!.Code.Should().Be("conflict");
    }

    // ------------------------------------------------------------------
    // Queries.
    // ------------------------------------------------------------------

    [Fact]
    public async Task GetBatchById_ReturnsBatch_AndUnknown_ReturnsNotFound()
    {
        var world = new World();
        var batch = world.SeedBatch(Guid.NewGuid(), "B-001");

        var found = await world.GetBatchByIdHandler().Handle(
            new GetBatchByIdQuery(batch.Id), CancellationToken.None);
        found.IsSuccess.Should().BeTrue();
        found.Value!.BatchCode.Should().Be("B-001");

        var unknown = await world.GetBatchByIdHandler().Handle(
            new GetBatchByIdQuery(Guid.NewGuid()), CancellationToken.None);
        unknown.IsFailure.Should().BeTrue();
        unknown.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task ListBatches_FiltersBySkuAndStatus_AndPages()
    {
        var world = new World();
        var skuId = Guid.NewGuid();
        world.SeedBatch(skuId, "B-001");
        var expired = world.SeedBatch(skuId, "B-002");
        expired.MarkStatus(Batch.Expired);
        world.SeedBatch(Guid.NewGuid(), "B-003");

        var bySku = await world.ListBatchesHandler().Handle(
            new ListBatchesQuery(new PaginationParams(1, 20), skuId, null), CancellationToken.None);
        bySku.IsSuccess.Should().BeTrue();
        bySku.Value!.Total.Should().Be(2);

        var byStatus = await world.ListBatchesHandler().Handle(
            new ListBatchesQuery(new PaginationParams(1, 20), null, Batch.Expired), CancellationToken.None);
        byStatus.Value!.Total.Should().Be(1);
        byStatus.Value.Items[0].BatchCode.Should().Be("B-002");

        var page = await world.ListBatchesHandler().Handle(
            new ListBatchesQuery(new PaginationParams(2, 2), null, null), CancellationToken.None);
        page.Value!.Total.Should().Be(3);
        page.Value.Items.Should().HaveCount(1);
    }

    [Fact]
    public async Task GetLedgerEntryById_AndListLedgerEntries_FilterByMovementType()
    {
        var world = new World();
        var (skuId, storeId) = world.SeedStock(10m);
        var row = world.Db.Ledger[0];

        var found = await world.GetLedgerEntryByIdHandler().Handle(
            new GetLedgerEntryByIdQuery(row.Id), CancellationToken.None);
        found.IsSuccess.Should().BeTrue();
        found.Value!.MovementType.Should().Be(InventoryLedger.In);

        var unknown = await world.GetLedgerEntryByIdHandler().Handle(
            new GetLedgerEntryByIdQuery(Guid.NewGuid()), CancellationToken.None);
        unknown.IsFailure.Should().BeTrue();
        unknown.Error!.Code.Should().Be("not_found");

        var listed = await world.ListLedgerEntriesHandler().Handle(
            new ListLedgerEntriesQuery(new PaginationParams(1, 20), null, null, null, null,
                InventoryLedger.In), CancellationToken.None);
        listed.Value!.Total.Should().Be(1);

        var none = await world.ListLedgerEntriesHandler().Handle(
            new ListLedgerEntriesQuery(new PaginationParams(1, 20), null, null, null, null,
                InventoryLedger.Out), CancellationToken.None);
        none.Value!.Total.Should().Be(0);
    }

    [Fact]
    public async Task GetStockBalance_AndGetAvailableToPromise_WorkedExample()
    {
        var world = new World();
        var (skuId, storeId) = world.SeedStock(28m);
        var balance = world.Balance(skuId, storeId);
        balance.Reserve(5m).IsSuccess.Should().BeTrue();
        balance.Allocate(3m).IsSuccess.Should().BeTrue();
        balance.Quarantine(2m).IsSuccess.Should().BeTrue();

        var found = await world.GetStockBalanceHandler().Handle(
            new GetStockBalanceQuery(skuId, storeId), CancellationToken.None);
        found.IsSuccess.Should().BeTrue();
        found.Value!.PhysicalQty.Should().Be(28m);
        found.Value.ReservedQty.Should().Be(5m);
        found.Value.AllocatedQty.Should().Be(3m);
        found.Value.QuarantinedQty.Should().Be(2m);
        // AvailableQty is a database-generated column — 0 in memory; the
        // query below proves the formula instead.

        var atp = await world.GetAvailableToPromiseHandler().Handle(
            new GetAvailableToPromiseQuery(skuId, storeId), CancellationToken.None);
        atp.IsSuccess.Should().BeTrue();
        atp.Value!.AvailableQty.Should().Be(18m);
        atp.Value.PhysicalQty.Should().Be(28m);

        var unknown = await world.GetStockBalanceHandler().Handle(
            new GetStockBalanceQuery(Guid.NewGuid(), Guid.NewGuid()), CancellationToken.None);
        unknown.IsFailure.Should().BeTrue();
        unknown.Error!.Code.Should().Be("not_found");

        var unknownAtp = await world.GetAvailableToPromiseHandler().Handle(
            new GetAvailableToPromiseQuery(Guid.NewGuid(), Guid.NewGuid()), CancellationToken.None);
        unknownAtp.IsFailure.Should().BeTrue();
        unknownAtp.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task ListStockBalances_FiltersByStore()
    {
        var world = new World();
        var storeA = Guid.NewGuid();
        var storeB = Guid.NewGuid();
        world.SeedStock(5m, Guid.NewGuid(), storeA);
        world.SeedStock(5m, Guid.NewGuid(), storeB);

        var listed = await world.ListStockBalancesHandler().Handle(
            new ListStockBalancesQuery(new PaginationParams(1, 20), storeA, null), CancellationToken.None);
        listed.Value!.Total.Should().Be(1);
        listed.Value.Items[0].StoreId.Should().Be(storeA);
    }

    [Fact]
    public async Task GetReservationById_AndListReservations_FilterByStatus()
    {
        var world = new World();
        var (skuId, storeId) = world.SeedStock(10m);
        var reservation = await world.SeedReservationAsync(skuId, storeId, 2m);

        var found = await world.GetReservationByIdHandler().Handle(
            new GetReservationByIdQuery(reservation.Id), CancellationToken.None);
        found.IsSuccess.Should().BeTrue();
        found.Value!.Qty.Should().Be(2m);

        var listed = await world.ListReservationsHandler().Handle(
            new ListReservationsQuery(new PaginationParams(1, 20), null, null, null,
                StockReservation.Active), CancellationToken.None);
        listed.Value!.Total.Should().Be(1);

        var released = await world.ListReservationsHandler().Handle(
            new ListReservationsQuery(new PaginationParams(1, 20), null, null, null,
                StockReservation.Released), CancellationToken.None);
        released.Value!.Total.Should().Be(0);
    }

    [Fact]
    public async Task GetAllocationById_AndListAllocations_FilterByStatus()
    {
        var world = new World();
        var (skuId, fromStore) = world.SeedStock(10m);
        var allocation = await world.SeedAllocationAsync(skuId, fromStore, Guid.NewGuid(), 2m);

        var found = await world.GetAllocationByIdHandler().Handle(
            new GetAllocationByIdQuery(allocation.Id), CancellationToken.None);
        found.IsSuccess.Should().BeTrue();
        found.Value!.Status.Should().Be(StockAllocation.Draft);

        var listed = await world.ListAllocationsHandler().Handle(
            new ListAllocationsQuery(new PaginationParams(1, 20), null, null, null,
                StockAllocation.Draft), CancellationToken.None);
        listed.Value!.Total.Should().Be(1);
    }

    [Fact]
    public async Task GetAdjustmentById_AndListAdjustments_FilterByStatus()
    {
        var world = new World();
        world.SeedReasonCode("RC-ADJ-01", ReasonCode.Adjustment);
        var (skuId, storeId) = world.SeedStock(10m);
        var adjustment = (await world.CreateAdjustmentHandler().Handle(
            new CreateAdjustmentCommand(new CreateAdjustmentRequest(skuId, storeId, 1m, "RC-ADJ-01")),
            CancellationToken.None)).Value!;

        var found = await world.GetAdjustmentByIdHandler().Handle(
            new GetAdjustmentByIdQuery(adjustment.Id), CancellationToken.None);
        found.IsSuccess.Should().BeTrue();
        found.Value!.QtyDelta.Should().Be(1m);

        var listed = await world.ListAdjustmentsHandler().Handle(
            new ListAdjustmentsQuery(new PaginationParams(1, 20), null, null,
                StockAdjustment.Draft), CancellationToken.None);
        listed.Value!.Total.Should().Be(1);
    }

    [Fact]
    public async Task GetCycleCountById_ListCycleCounts_AndListCycleCountLines()
    {
        var world = new World();
        var storeId = Guid.NewGuid();
        var count = await world.SeedInProgressCountAsync(storeId);
        var skuId = Guid.NewGuid();
        await world.AddCycleCountLineHandler().Handle(
            new AddCycleCountLineCommand(count.Id, new AddCycleCountLineRequest(skuId, 5m, 5m)),
            CancellationToken.None);

        var found = await world.GetCycleCountByIdHandler().Handle(
            new GetCycleCountByIdQuery(count.Id), CancellationToken.None);
        found.IsSuccess.Should().BeTrue();
        found.Value!.Status.Should().Be(CycleCount.InProgress);

        var listed = await world.ListCycleCountsHandler().Handle(
            new ListCycleCountsQuery(new PaginationParams(1, 20), storeId, null), CancellationToken.None);
        listed.Value!.Total.Should().Be(1);

        var lines = await world.ListCycleCountLinesHandler().Handle(
            new ListCycleCountLinesQuery(count.Id, new PaginationParams(1, 20), null), CancellationToken.None);
        lines.Value!.Total.Should().Be(1);
        lines.Value.Items[0].SkuId.Should().Be(skuId);
    }

    [Fact]
    public async Task GetReasonCodeById_AndListReasonCodes_FilterByCategory()
    {
        var world = new World();
        var reason = world.SeedReasonCode("RC-001", ReasonCode.Damage, "dmg");
        world.SeedReasonCode("RC-002", ReasonCode.Return, null);

        var found = await world.GetReasonCodeByIdHandler().Handle(
            new GetReasonCodeByIdQuery(reason.Id), CancellationToken.None);
        found.IsSuccess.Should().BeTrue();
        found.Value!.Code.Should().Be("RC-001");

        var listed = await world.ListReasonCodesHandler().Handle(
            new ListReasonCodesQuery(new PaginationParams(1, 20), ReasonCode.Damage), CancellationToken.None);
        listed.Value!.Total.Should().Be(1);
        listed.Value.Items[0].Code.Should().Be("RC-001");
    }

    // ------------------------------------------------------------------
    // Consumers.
    // ------------------------------------------------------------------

    [Fact]
    public async Task ProcurementGoodsReceived_PostsEachAcceptedLine_EmitsStockReceivedPerLine()
    {
        var world = new World();
        var storeId = Guid.NewGuid();
        var skuA = Guid.NewGuid();
        var skuB = Guid.NewGuid();
        var grnId = Guid.NewGuid();
        var evt = new ProcurementGoodsReceived(world.TenantId, grnId, "GRN-1001",
            Guid.NewGuid(), storeId,
            new[]
            {
                new ProcurementGoodsReceivedLineItem(skuA, Guid.NewGuid(), 10m, null),
                new ProcurementGoodsReceivedLineItem(skuB, Guid.NewGuid(), 5m, null),
            },
            DateTimeOffset.UtcNow);

        var result = await world.ProcurementGoodsReceivedHandler().HandleAsync(evt);

        result.IsSuccess.Should().BeTrue();
        world.Balance(skuA, storeId, world.TenantId).PhysicalQty.Should().Be(10m);
        world.Balance(skuB, storeId, world.TenantId).PhysicalQty.Should().Be(5m);
        world.Db.Ledger.Should().HaveCount(2);
        world.Db.Ledger.Should().OnlyContain(l => l.MovementType == InventoryLedger.In);
        world.Outbox.Written.Should().HaveCount(2);
        world.Outbox.Written.Should().OnlyContain(w => w.EventType == nameof(InventoryStockReceived));
        var payload = (InventoryStockReceived)world.Outbox.Written[0].Payload;
        payload.DocumentType.Should().Be("GRN");
        payload.DocumentId.Should().Be(grnId);
    }

    [Fact]
    public async Task ProcurementGoodsReceived_Redelivery_IsNoOp_AndZeroQtyLine_Skipped()
    {
        var world = new World();
        var storeId = Guid.NewGuid();
        var skuId = Guid.NewGuid();
        var grnId = Guid.NewGuid();
        var evt = new ProcurementGoodsReceived(world.TenantId, grnId, "GRN-1001",
            Guid.NewGuid(), storeId,
            new[]
            {
                new ProcurementGoodsReceivedLineItem(skuId, Guid.NewGuid(), 4m, null),
                new ProcurementGoodsReceivedLineItem(Guid.NewGuid(), Guid.NewGuid(), 0m, null),
            },
            DateTimeOffset.UtcNow);

        var first = await world.ProcurementGoodsReceivedHandler().HandleAsync(evt);
        first.IsSuccess.Should().BeTrue();
        var second = await world.ProcurementGoodsReceivedHandler().HandleAsync(evt);
        second.IsSuccess.Should().BeTrue();

        world.Db.Ledger.Should().ContainSingle();
        world.Balance(skuId, storeId, world.TenantId).PhysicalQty.Should().Be(4m);
        world.Outbox.Written.Should().ContainSingle();
    }

    [Fact]
    public async Task ProductionReceiptPosted_PostsFinishedGoods_EmitsStockReceived()
    {
        var world = new World();
        var storeId = Guid.NewGuid();
        var fgSkuId = Guid.NewGuid();
        var receiptId = Guid.NewGuid();
        var evt = new ProductionReceiptPosted(world.TenantId, receiptId, Guid.NewGuid(),
            storeId, fgSkuId, 5m, null, DateTimeOffset.UtcNow);

        var result = await world.ProductionReceiptPostedHandler().HandleAsync(evt);

        result.IsSuccess.Should().BeTrue();
        world.Balance(fgSkuId, storeId, world.TenantId).PhysicalQty.Should().Be(5m);
        var row = world.Db.Ledger.Should().ContainSingle().Subject;
        row.MovementType.Should().Be(InventoryLedger.In);
        row.DocumentType.Should().Be("WORK_ORDER");
        world.Outbox.Written.Should().ContainSingle();
        world.Outbox.Written[0].EventType.Should().Be(nameof(InventoryStockReceived));
    }

    [Fact]
    public async Task ProductionReceiptPosted_Redelivery_IsNoOp()
    {
        var world = new World();
        var storeId = Guid.NewGuid();
        var evt = new ProductionReceiptPosted(world.TenantId, Guid.NewGuid(), Guid.NewGuid(),
            storeId, Guid.NewGuid(), 5m, null, DateTimeOffset.UtcNow);

        await world.ProductionReceiptPostedHandler().HandleAsync(evt);
        var second = await world.ProductionReceiptPostedHandler().HandleAsync(evt);

        second.IsSuccess.Should().BeTrue();
        world.Db.Ledger.Should().ContainSingle();
        world.Outbox.Written.Should().ContainSingle();
    }

    [Fact]
    public async Task ProductionRawMaterialIssued_DecrementsStock_NoOutboxEvent()
    {
        var world = new World();
        var storeId = Guid.NewGuid();
        var rawSkuId = Guid.NewGuid();
        world.SeedStock(10m, rawSkuId, storeId, world.TenantId);
        var evt = new ProductionRawMaterialIssued(world.TenantId, Guid.NewGuid(),
            Guid.NewGuid(), storeId, rawSkuId, 4m, DateTimeOffset.UtcNow);

        var result = await world.ProductionRawMaterialIssuedHandler().HandleAsync(evt);

        result.IsSuccess.Should().BeTrue();
        world.Balance(rawSkuId, storeId, world.TenantId).PhysicalQty.Should().Be(6m);
        var row = world.Db.Ledger.Should().ContainSingle(l => l.MovementType == InventoryLedger.Out).Subject;
        row.DocumentType.Should().Be("WORK_ORDER");
        world.Outbox.Written.Should().BeEmpty(); // mirrors Production's own event — no re-emit
    }

    [Fact]
    public async Task ProductionRawMaterialIssued_Redelivery_IsNoOp_AndOverIssue_ReturnsFailure()
    {
        var world = new World();
        var storeId = Guid.NewGuid();
        var rawSkuId = Guid.NewGuid();
        world.SeedStock(3m, rawSkuId, storeId, world.TenantId);
        var evt = new ProductionRawMaterialIssued(world.TenantId, Guid.NewGuid(),
            Guid.NewGuid(), storeId, rawSkuId, 2m, DateTimeOffset.UtcNow);

        await world.ProductionRawMaterialIssuedHandler().HandleAsync(evt);
        var second = await world.ProductionRawMaterialIssuedHandler().HandleAsync(evt);
        second.IsSuccess.Should().BeTrue();
        world.Balance(rawSkuId, storeId, world.TenantId).PhysicalQty.Should().Be(1m);
        world.Db.Ledger.Should().ContainSingle(l => l.MovementType == InventoryLedger.Out);

        var over = new ProductionRawMaterialIssued(world.TenantId, Guid.NewGuid(),
            Guid.NewGuid(), storeId, rawSkuId, 5m, DateTimeOffset.UtcNow);
        var overResult = await world.ProductionRawMaterialIssuedHandler().HandleAsync(over);
        overResult.IsFailure.Should().BeTrue();
        world.Balance(rawSkuId, storeId, world.TenantId).PhysicalQty.Should().Be(1m);
    }

    [Fact]
    public async Task Consumer_TenantComesFromEvent_NotFromAmbientProvider()
    {
        // The event tenant is the authority in a background worker: the
        // ambient provider would fall back to the configured default tenant.
        var world = new World();
        var eventTenant = Guid.NewGuid();
        var storeId = Guid.NewGuid();
        var skuId = Guid.NewGuid();
        var evt = new ProcurementGoodsReceived(eventTenant, Guid.NewGuid(), "GRN-1001",
            Guid.NewGuid(), storeId,
            new[] { new ProcurementGoodsReceivedLineItem(skuId, Guid.NewGuid(), 7m, null) },
            DateTimeOffset.UtcNow);

        var result = await world.ProcurementGoodsReceivedHandler().HandleAsync(evt);

        result.IsSuccess.Should().BeTrue();
        var balance = world.Balance(skuId, storeId, eventTenant);
        balance.Should().NotBeNull();
        balance.PhysicalQty.Should().Be(7m);
        world.Db.Ledger.Should().ContainSingle(l => l.TenantId == eventTenant);
        world.Inbox.Recorded.Should().ContainSingle();
        world.Inbox.Recorded[0].TenantId.Should().Be(eventTenant);
    }


    // ------------------------------------------------------------------
    // Integration pass L1–L5 consumers (2026-12-19).
    // ------------------------------------------------------------------

    [Fact]
    public async Task L1_PosSaleCompleted_PostsOutPerLine_AndRedeliveryIsNoOp()
    {
        var world = new World();
        var (skuId, storeId) = world.SeedStock(10m, tenantId: world.TenantId);
        var saleId = Guid.NewGuid();
        var batchId = Guid.NewGuid();
        var evt = new PosSaleCompleted(world.TenantId, saleId, "INV-1", storeId,
            Guid.NewGuid(), Guid.NewGuid(), 300m,
            new[] { new PosSaleLineItem(skuId, 3m, batchId) }, DateTimeOffset.UtcNow);

        var result = await world.PosSaleCompletedHandler().HandleAsync(evt);
        var redelivery = await world.PosSaleCompletedHandler().HandleAsync(evt);

        result.IsSuccess.Should().BeTrue();
        redelivery.IsSuccess.Should().BeTrue();
        world.Balance(skuId, storeId, world.TenantId).PhysicalQty.Should().Be(7m);
        var row = world.Db.Ledger.Should().ContainSingle(
            l => l.MovementType == InventoryLedger.Out).Subject;
        row.DocumentType.Should().Be("POS");
        row.DocumentId.Should().Be(saleId);
        row.DocumentNumber.Should().Be("INV-1");
        row.BatchId.Should().Be(batchId);
        row.Qty.Should().Be(3m);
        row.TenantId.Should().Be(world.TenantId);
        world.Db.Reservations.Should().BeEmpty(); // direct posting, no reservation
        world.Outbox.Written.Should().BeEmpty(); // mirrors POS's own event
    }

    [Fact]
    public async Task L1_PosSaleCompleted_InsufficientStock_Fails_NothingPosted()
    {
        var world = new World();
        var (skuId, storeId) = world.SeedStock(2m, tenantId: world.TenantId);
        var evt = new PosSaleCompleted(world.TenantId, Guid.NewGuid(), "INV-2", storeId,
            Guid.NewGuid(), Guid.NewGuid(), 500m,
            new[] { new PosSaleLineItem(skuId, 5m, null) }, DateTimeOffset.UtcNow);

        var result = await world.PosSaleCompletedHandler().HandleAsync(evt);

        result.IsFailure.Should().BeTrue();
        world.Balance(skuId, storeId, world.TenantId).PhysicalQty.Should().Be(2m);
        world.Db.Ledger.Should().NotContain(l => l.MovementType == InventoryLedger.Out);
    }

    [Fact]
    public async Task L2_PosSaleVoided_PostsBackIn_AndRedeliveryIsNoOp()
    {
        var world = new World();
        var (skuId, storeId) = world.SeedStock(7m, tenantId: world.TenantId);
        var saleId = Guid.NewGuid();
        var evt = new PosSaleVoided(world.TenantId, saleId, "INV-1", storeId, 300m,
            new[] { new PosSaleLineItem(skuId, 3m, null) }, DateTimeOffset.UtcNow);

        var result = await world.PosSaleVoidedHandler().HandleAsync(evt);
        var redelivery = await world.PosSaleVoidedHandler().HandleAsync(evt);

        result.IsSuccess.Should().BeTrue();
        redelivery.IsSuccess.Should().BeTrue();
        world.Balance(skuId, storeId, world.TenantId).PhysicalQty.Should().Be(10m);
        world.Db.Ledger.Should().ContainSingle(l =>
            l.MovementType == InventoryLedger.In && l.DocumentType == "POS"
            && l.DocumentId == saleId && l.Qty == 3m && l.TenantId == world.TenantId);
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task L3_OrderConfirmed_ReservesPerSku_AggregatesDuplicates_AndRedeliveryIsNoOp()
    {
        var world = new World();
        var (skuId, storeId) = world.SeedStock(10m, tenantId: world.TenantId);
        var orderId = Guid.NewGuid();
        var evt = new OrderConfirmed(world.TenantId, orderId, "ORD-1", Guid.NewGuid(),
            storeId, null, 1000m,
            new[] { new OrderLineItem(skuId, 4m), new OrderLineItem(skuId, 6m) },
            DateTimeOffset.UtcNow);

        var result = await world.OrderConfirmedHandler().HandleAsync(evt);
        var redelivery = await world.OrderConfirmedHandler().HandleAsync(evt);

        result.IsSuccess.Should().BeTrue();
        redelivery.IsSuccess.Should().BeTrue();
        var reservation = world.Db.Reservations.Should().ContainSingle().Subject;
        reservation.SourceType.Should().Be(StockReservation.B2B);
        reservation.SourceId.Should().Be(orderId);
        reservation.StoreId.Should().Be(storeId);
        reservation.Qty.Should().Be(10m);
        reservation.TenantId.Should().Be(world.TenantId);
        reservation.Status.Should().Be(StockReservation.Active);
        world.Balance(skuId, storeId, world.TenantId).ReservedQty.Should().Be(10m);
        var created = world.Outbox.Written.Should().ContainSingle(
            w => w.EventType == nameof(InventoryReservationCreated)).Subject;
        ((InventoryReservationCreated)created.Payload).Qty.Should().Be(10m);
        ((InventoryReservationCreated)created.Payload).TenantId.Should().Be(world.TenantId);
    }

    [Fact]
    public async Task L3_OrderConfirmed_InsufficientStock_Fails_NoReservationTaken()
    {
        var world = new World();
        var (skuId, storeId) = world.SeedStock(5m, tenantId: world.TenantId);
        var evt = new OrderConfirmed(world.TenantId, Guid.NewGuid(), "ORD-2",
            Guid.NewGuid(), storeId, null, 1000m,
            new[] { new OrderLineItem(skuId, 10m) }, DateTimeOffset.UtcNow);

        var result = await world.OrderConfirmedHandler().HandleAsync(evt);

        result.IsFailure.Should().BeTrue();
        world.Db.Reservations.Should().BeEmpty();
        world.Balance(skuId, storeId, world.TenantId).ReservedQty.Should().Be(0m);
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task L4_OrderCancelled_DraftCancel_IsSuccessNoOp_InboxStillRecorded()
    {
        var world = new World();
        var orderId = Guid.NewGuid();
        var evt = new OrderCancelled(world.TenantId, orderId, "ORD-3", null,
            WasConfirmed: false,
            new[] { new OrderLineItem(Guid.NewGuid(), 2m) }, DateTimeOffset.UtcNow);

        var result = await world.OrderCancelledHandler().HandleAsync(evt);

        result.IsSuccess.Should().BeTrue();
        world.Inbox.Recorded.Should().ContainSingle(
            r => r.EventId == $"OrderCancelled:{orderId}");
        world.Db.Reservations.Should().BeEmpty();
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task L4_OrderCancelled_ConfirmedCancel_ReleasesRemainingHold()
    {
        var world = new World();
        var (skuId, storeId) = world.SeedStock(10m, tenantId: world.TenantId);
        var orderId = Guid.NewGuid();
        await world.OrderConfirmedHandler().HandleAsync(new OrderConfirmed(
            world.TenantId, orderId, "ORD-4", Guid.NewGuid(), storeId, null, 1000m,
            new[] { new OrderLineItem(skuId, 10m) }, DateTimeOffset.UtcNow));
        // Ship 4 of the 10 first: the cancel must release only the remaining 6.
        await world.OrderFulfilmentDispatchedHandler().HandleAsync(
            new OrderFulfilmentDispatched(world.TenantId, Guid.NewGuid(), orderId, null,
                new[] { new OrderLineItem(skuId, 4m) }, DateTimeOffset.UtcNow));
        world.Outbox.Written.Clear();

        var result = await world.OrderCancelledHandler().HandleAsync(
            new OrderCancelled(world.TenantId, orderId, "ORD-4", null,
                WasConfirmed: true,
                new[] { new OrderLineItem(skuId, 10m) }, DateTimeOffset.UtcNow));

        result.IsSuccess.Should().BeTrue();
        world.Db.Reservations.Single().Status.Should().Be(StockReservation.Released);
        var balance = world.Balance(skuId, storeId, world.TenantId);
        balance.ReservedQty.Should().Be(0m);
        balance.PhysicalQty.Should().Be(6m); // the dispatched 4 stay out
        var released = world.Outbox.Written.Should().ContainSingle(
            w => w.EventType == nameof(InventoryReservationReleased)).Subject;
        ((InventoryReservationReleased)released.Payload).Qty.Should().Be(6m);
    }

    [Fact]
    public async Task L4_OrderCancelled_ConfirmedButNoReservation_Fails_NotSilentSkip()
    {
        var world = new World();
        var evt = new OrderCancelled(world.TenantId, Guid.NewGuid(), "ORD-5", null,
            WasConfirmed: true,
            new[] { new OrderLineItem(Guid.NewGuid(), 2m) }, DateTimeOffset.UtcNow);

        var result = await world.OrderCancelledHandler().HandleAsync(evt);

        result.IsFailure.Should().BeTrue();
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task L5_Dispatch_PartialConsumeTwice_10Then4Then6()
    {
        var world = new World();
        var (skuId, storeId) = world.SeedStock(10m, tenantId: world.TenantId);
        var orderId = Guid.NewGuid();
        await world.OrderConfirmedHandler().HandleAsync(new OrderConfirmed(
            world.TenantId, orderId, "ORD-6", Guid.NewGuid(), storeId, null, 1000m,
            new[] { new OrderLineItem(skuId, 10m) }, DateTimeOffset.UtcNow));

        var first = await world.OrderFulfilmentDispatchedHandler().HandleAsync(
            new OrderFulfilmentDispatched(world.TenantId, Guid.NewGuid(), orderId, null,
                new[] { new OrderLineItem(skuId, 4m) }, DateTimeOffset.UtcNow));

        first.IsSuccess.Should().BeTrue();
        var reservation = world.Db.Reservations.Single();
        reservation.Status.Should().Be(StockReservation.Active);
        reservation.Qty.Should().Be(10m); // original, never reduced
        reservation.QtyConsumed.Should().Be(4m);
        reservation.RemainingQty.Should().Be(6m);
        var balance = world.Balance(skuId, storeId, world.TenantId);
        balance.PhysicalQty.Should().Be(6m);
        balance.ReservedQty.Should().Be(6m);

        var secondEvt = new OrderFulfilmentDispatched(world.TenantId, Guid.NewGuid(),
            orderId, null, new[] { new OrderLineItem(skuId, 6m) }, DateTimeOffset.UtcNow);
        var second = await world.OrderFulfilmentDispatchedHandler().HandleAsync(secondEvt);
        var redelivery = await world.OrderFulfilmentDispatchedHandler().HandleAsync(secondEvt);

        second.IsSuccess.Should().BeTrue();
        redelivery.IsSuccess.Should().BeTrue();
        reservation.Status.Should().Be(StockReservation.Consumed);
        reservation.QtyConsumed.Should().Be(10m);
        reservation.RemainingQty.Should().Be(0m);
        balance.PhysicalQty.Should().Be(0m);
        balance.ReservedQty.Should().Be(0m);
        var outRows = world.Db.Ledger
            .Where(l => l.MovementType == InventoryLedger.Out).ToList();
        outRows.Select(l => l.Qty).Should().Equal(4m, 6m);
        outRows.Should().OnlyContain(l => l.DocumentType == StockReservation.B2B
            && l.DocumentId == orderId && l.TenantId == world.TenantId);
        var consumed = world.Outbox.Written
            .Where(w => w.EventType == nameof(InventoryReservationConsumed))
            .Select(w => ((InventoryReservationConsumed)w.Payload).Qty).ToList();
        consumed.Should().Equal(4m, 6m);
    }

    [Fact]
    public async Task L5_Dispatch_OverConsume_Fails_NothingConsumed()
    {
        var world = new World();
        var (skuId, storeId) = world.SeedStock(10m, tenantId: world.TenantId);
        var orderId = Guid.NewGuid();
        await world.OrderConfirmedHandler().HandleAsync(new OrderConfirmed(
            world.TenantId, orderId, "ORD-7", Guid.NewGuid(), storeId, null, 1000m,
            new[] { new OrderLineItem(skuId, 10m) }, DateTimeOffset.UtcNow));

        var result = await world.OrderFulfilmentDispatchedHandler().HandleAsync(
            new OrderFulfilmentDispatched(world.TenantId, Guid.NewGuid(), orderId, null,
                new[] { new OrderLineItem(skuId, 11m) }, DateTimeOffset.UtcNow));

        result.IsFailure.Should().BeTrue();
        var reservation = world.Db.Reservations.Single();
        reservation.Status.Should().Be(StockReservation.Active);
        reservation.QtyConsumed.Should().Be(0m);
        world.Balance(skuId, storeId, world.TenantId).PhysicalQty.Should().Be(10m);
        world.Db.Ledger.Should().NotContain(l => l.MovementType == InventoryLedger.Out);
    }

    [Fact]
    public async Task L5_Dispatch_NoActiveReservation_Fails_NotSilentSkip()
    {
        var world = new World();
        var result = await world.OrderFulfilmentDispatchedHandler().HandleAsync(
            new OrderFulfilmentDispatched(world.TenantId, Guid.NewGuid(), Guid.NewGuid(),
                null, new[] { new OrderLineItem(Guid.NewGuid(), 1m) },
                DateTimeOffset.UtcNow));

        result.IsFailure.Should().BeTrue();
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task ConsumeReservation_PartialQty_StaysActive_ThenRemainderConsumes()
    {
        var world = new World();
        var (skuId, storeId) = world.SeedStock(10m);
        var reservation = await world.SeedReservationAsync(skuId, storeId, 10m,
            StockReservation.B2B, Guid.NewGuid());

        var partial = await world.ConsumeReservationHandler().Handle(
            new ConsumeReservationCommand(reservation.Id, 4m), CancellationToken.None);

        partial.IsSuccess.Should().BeTrue();
        partial.Value!.Status.Should().Be(StockReservation.Active);
        partial.Value.Qty.Should().Be(10m);
        partial.Value.QtyConsumed.Should().Be(4m);
        partial.Value.RemainingQty.Should().Be(6m);
        world.Balance(skuId, storeId).PhysicalQty.Should().Be(6m);
        world.Balance(skuId, storeId).ReservedQty.Should().Be(6m);

        var over = await world.ConsumeReservationHandler().Handle(
            new ConsumeReservationCommand(reservation.Id, 7m), CancellationToken.None);
        over.IsFailure.Should().BeTrue();

        var rest = await world.ConsumeReservationHandler().Handle(
            new ConsumeReservationCommand(reservation.Id), CancellationToken.None);
        rest.IsSuccess.Should().BeTrue();
        rest.Value!.Status.Should().Be(StockReservation.Consumed);
        rest.Value.RemainingQty.Should().Be(0m);
        world.Balance(skuId, storeId).PhysicalQty.Should().Be(0m);
        world.Balance(skuId, storeId).ReservedQty.Should().Be(0m);
    }

    // ------------------------------------------------------------------
    // Integration pass L6–L10 returns consumers (2026-12-19).
    // ------------------------------------------------------------------

    private static ReturnReceived ReceivedEvent(Guid tenantId, Guid returnId, Guid storeId,
        params ReturnLineItem[] lines) =>
        new(tenantId, returnId, "RET-1", "POS_SALE", Guid.NewGuid(), storeId, lines,
            DateTimeOffset.UtcNow);

    [Fact]
    public async Task L6_ReturnReceived_SoldThroughSku_PostsInThenQuarantines_AvailableUnchanged()
    {
        // The §7.1 trap: the SKU sold through (available 0), so quarantine
        // alone would fail. L6 posts the goods back in first, then holds
        // exactly those goods.
        var world = new World();
        var (skuId, storeId) = world.SeedStock(10m, tenantId: world.TenantId);
        await world.PosSaleCompletedHandler().HandleAsync(new PosSaleCompleted(
            world.TenantId, Guid.NewGuid(), "INV-1", storeId, Guid.NewGuid(),
            Guid.NewGuid(), 300m, new[] { new PosSaleLineItem(skuId, 10m, null) },
            DateTimeOffset.UtcNow));
        world.Balance(skuId, storeId, world.TenantId).Available().Should().Be(0m);
        world.Outbox.Written.Clear();
        var returnId = Guid.NewGuid();
        var evt = ReceivedEvent(world.TenantId, returnId, storeId,
            new ReturnLineItem(skuId, 10m, 0m, 0m, "GOOD"));

        var result = await world.ReturnReceivedHandler().HandleAsync(evt);
        var redelivery = await world.ReturnReceivedHandler().HandleAsync(evt);

        result.IsSuccess.Should().BeTrue();
        redelivery.IsSuccess.Should().BeTrue();
        var balance = world.Balance(skuId, storeId, world.TenantId);
        balance.PhysicalQty.Should().Be(10m);
        balance.QuarantinedQty.Should().Be(10m);
        balance.Available().Should().Be(0m); // unchanged by the receipt
        var row = world.Db.Ledger.Should().ContainSingle(
            l => l.MovementType == InventoryLedger.In && l.DocumentType == "RETURN").Subject;
        row.DocumentId.Should().Be(returnId);
        row.DocumentNumber.Should().Be("RET-1");
        row.Qty.Should().Be(10m);
        row.TenantId.Should().Be(world.TenantId);
        var quarantined = world.Outbox.Written.Should().ContainSingle(
            w => w.EventType == nameof(InventoryStockQuarantined)).Subject;
        ((InventoryStockQuarantined)quarantined.Payload).Qty.Should().Be(10m);
    }

    [Fact]
    public async Task L6_ReturnReceived_NeverStockedSku_CreatesBalance_AggregatesDuplicates()
    {
        var world = new World();
        var skuId = Guid.NewGuid();
        var storeId = Guid.NewGuid();
        var evt = ReceivedEvent(world.TenantId, Guid.NewGuid(), storeId,
            new ReturnLineItem(skuId, 4m, 0m, 0m, "GOOD"),
            new ReturnLineItem(skuId, 6m, 0m, 0m, "DAMAGED"));

        var result = await world.ReturnReceivedHandler().HandleAsync(evt);

        result.IsSuccess.Should().BeTrue();
        var balance = world.Balance(skuId, storeId, world.TenantId);
        balance.PhysicalQty.Should().Be(10m);
        balance.QuarantinedQty.Should().Be(10m);
        balance.Available().Should().Be(0m);
        world.Db.Ledger.Should().ContainSingle(l => l.DocumentType == "RETURN")
            .Which.Qty.Should().Be(10m);
    }

    [Fact]
    public async Task L6_ReturnReceived_EmptyStore_Fails_NothingPosted()
    {
        var world = new World();
        var evt = ReceivedEvent(world.TenantId, Guid.NewGuid(), Guid.Empty,
            new ReturnLineItem(Guid.NewGuid(), 1m, 0m, 0m, "GOOD"));

        var result = await world.ReturnReceivedHandler().HandleAsync(evt);

        result.IsFailure.Should().BeTrue();
        world.Db.Balances.Should().BeEmpty();
        world.Db.Ledger.Should().BeEmpty();
    }

    [Fact]
    public async Task L7_ReturnRestocked_Mixed7Restock3Dispose_OneTransaction_RedeliveryNoOp()
    {
        var world = new World();
        var skuId = Guid.NewGuid();
        var storeId = Guid.NewGuid();
        var returnId = Guid.NewGuid();
        await world.ReturnReceivedHandler().HandleAsync(
            ReceivedEvent(world.TenantId, returnId, storeId,
                new ReturnLineItem(skuId, 10m, 0m, 0m, "DAMAGED")));
        world.Outbox.Written.Clear();
        var evt = new ReturnRestocked(world.TenantId, returnId, "RET-1", "POS_SALE",
            Guid.NewGuid(), storeId,
            new[] { new ReturnLineItem(skuId, 10m, 7m, 3m, "DAMAGED") },
            DateTimeOffset.UtcNow);

        var result = await world.ReturnRestockedHandler().HandleAsync(evt);
        var redelivery = await world.ReturnRestockedHandler().HandleAsync(evt);

        result.IsSuccess.Should().BeTrue();
        redelivery.IsSuccess.Should().BeTrue();
        var balance = world.Balance(skuId, storeId, world.TenantId);
        balance.PhysicalQty.Should().Be(7m); // 10 in, 3 written off
        balance.QuarantinedQty.Should().Be(0m);
        balance.Available().Should().Be(7m);
        // Exactly one OUT row, for the disposed portion only — the release
        // writes no ledger row and the disposal must not double-post.
        var outRow = world.Db.Ledger.Should().ContainSingle(
            l => l.MovementType == InventoryLedger.Out).Subject;
        outRow.DocumentType.Should().Be("QUARANTINE_DISPOSAL");
        outRow.DocumentId.Should().Be(returnId);
        outRow.Qty.Should().Be(3m);
        var released = world.Outbox.Written
            .Where(w => w.EventType == nameof(InventoryQuarantineReleased))
            .Select(w => ((InventoryQuarantineReleased)w.Payload).Qty).ToList();
        released.Should().Equal(7m, 3m);
    }

    [Fact]
    public async Task L7_ReturnRestocked_MoreThanQuarantined_Fails_NothingMoved()
    {
        // L6 has not landed for the full quantity: fail and nack, never skip.
        var world = new World();
        var skuId = Guid.NewGuid();
        var storeId = Guid.NewGuid();
        await world.ReturnReceivedHandler().HandleAsync(
            ReceivedEvent(world.TenantId, Guid.NewGuid(), storeId,
                new ReturnLineItem(skuId, 4m, 0m, 0m, "GOOD")));

        var result = await world.ReturnRestockedHandler().HandleAsync(
            new ReturnRestocked(world.TenantId, Guid.NewGuid(), "RET-2", "POS_SALE",
                Guid.NewGuid(), storeId,
                new[] { new ReturnLineItem(skuId, 10m, 7m, 3m, "GOOD") },
                DateTimeOffset.UtcNow));

        result.IsFailure.Should().BeTrue();
        var balance = world.Balance(skuId, storeId, world.TenantId);
        balance.PhysicalQty.Should().Be(4m);
        balance.QuarantinedQty.Should().Be(4m);
        world.Db.Ledger.Should().NotContain(l => l.MovementType == InventoryLedger.Out);
    }

    [Fact]
    public async Task L8_ReturnDisposed_WritesOffQuarantined_OneOutRow_RedeliveryNoOp()
    {
        var world = new World();
        var skuId = Guid.NewGuid();
        var storeId = Guid.NewGuid();
        var returnId = Guid.NewGuid();
        await world.ReturnReceivedHandler().HandleAsync(
            ReceivedEvent(world.TenantId, returnId, storeId,
                new ReturnLineItem(skuId, 5m, 0m, 0m, "EXPIRED")));
        var evt = new ReturnDisposed(world.TenantId, returnId, "RET-1", "POS_SALE",
            Guid.NewGuid(), storeId,
            new[] { new ReturnLineItem(skuId, 5m, 0m, 5m, "EXPIRED") },
            DateTimeOffset.UtcNow);

        var result = await world.ReturnDisposedHandler().HandleAsync(evt);
        var redelivery = await world.ReturnDisposedHandler().HandleAsync(evt);

        result.IsSuccess.Should().BeTrue();
        redelivery.IsSuccess.Should().BeTrue();
        var balance = world.Balance(skuId, storeId, world.TenantId);
        balance.PhysicalQty.Should().Be(0m);
        balance.QuarantinedQty.Should().Be(0m);
        balance.Available().Should().Be(0m);
        var outRow = world.Db.Ledger.Should().ContainSingle(
            l => l.MovementType == InventoryLedger.Out).Subject;
        outRow.DocumentType.Should().Be("QUARANTINE_DISPOSAL");
        outRow.DocumentId.Should().Be(returnId);
        outRow.Qty.Should().Be(5m);
    }

    [Fact]
    public async Task L9_ReturnExchanged_DispositionsReturned_AndPostsReplacementOut()
    {
        var world = new World();
        var returnedSku = Guid.NewGuid();
        var storeId = Guid.NewGuid();
        var (replacementSku, _) = world.SeedStock(5m, storeId: storeId,
            tenantId: world.TenantId);
        var returnId = Guid.NewGuid();
        await world.ReturnReceivedHandler().HandleAsync(
            ReceivedEvent(world.TenantId, returnId, storeId,
                new ReturnLineItem(returnedSku, 10m, 0m, 0m, "DAMAGED")));
        var evt = new ReturnExchanged(world.TenantId, returnId, Guid.NewGuid(),
            "POS_SALE", Guid.NewGuid(), storeId, replacementSku, 1m, 50m,
            new[] { new ReturnLineItem(returnedSku, 10m, 7m, 3m, "DAMAGED") },
            DateTimeOffset.UtcNow);

        var result = await world.ReturnExchangedHandler().HandleAsync(evt);
        var redelivery = await world.ReturnExchangedHandler().HandleAsync(evt);

        result.IsSuccess.Should().BeTrue();
        redelivery.IsSuccess.Should().BeTrue();
        var returned = world.Balance(returnedSku, storeId, world.TenantId);
        returned.PhysicalQty.Should().Be(7m);
        returned.QuarantinedQty.Should().Be(0m); // no stranded quarantine
        returned.Available().Should().Be(7m);
        world.Balance(replacementSku, storeId, world.TenantId).PhysicalQty.Should().Be(4m);
        var exchangeRow = world.Db.Ledger.Should().ContainSingle(
            l => l.DocumentType == "EXCHANGE").Subject;
        exchangeRow.DocumentId.Should().Be(returnId);
        exchangeRow.SkuId.Should().Be(replacementSku);
        exchangeRow.Qty.Should().Be(1m);
        world.Db.Ledger.Should().ContainSingle(
            l => l.DocumentType == "QUARANTINE_DISPOSAL" && l.Qty == 3m);
    }

    [Fact]
    public async Task L9_ReturnExchanged_SameSkuReplacement_UsesRestockedUnit()
    {
        // No other stock: the replacement is the restocked unit itself, so
        // availability must be judged after the disposition release.
        var world = new World();
        var skuId = Guid.NewGuid();
        var storeId = Guid.NewGuid();
        var returnId = Guid.NewGuid();
        await world.ReturnReceivedHandler().HandleAsync(
            ReceivedEvent(world.TenantId, returnId, storeId,
                new ReturnLineItem(skuId, 1m, 0m, 0m, "GOOD")));

        var result = await world.ReturnExchangedHandler().HandleAsync(
            new ReturnExchanged(world.TenantId, returnId, Guid.NewGuid(), "POS_SALE",
                Guid.NewGuid(), storeId, skuId, 1m, 0m,
                new[] { new ReturnLineItem(skuId, 1m, 1m, 0m, "GOOD") },
                DateTimeOffset.UtcNow));

        result.IsSuccess.Should().BeTrue();
        var balance = world.Balance(skuId, storeId, world.TenantId);
        balance.PhysicalQty.Should().Be(0m);
        balance.QuarantinedQty.Should().Be(0m);
        balance.Available().Should().Be(0m);
    }

    [Fact]
    public async Task L9_ReturnExchanged_ReplacementUnavailable_Fails_NothingMoved()
    {
        var world = new World();
        var returnedSku = Guid.NewGuid();
        var storeId = Guid.NewGuid();
        var returnId = Guid.NewGuid();
        await world.ReturnReceivedHandler().HandleAsync(
            ReceivedEvent(world.TenantId, returnId, storeId,
                new ReturnLineItem(returnedSku, 2m, 0m, 0m, "GOOD")));

        var result = await world.ReturnExchangedHandler().HandleAsync(
            new ReturnExchanged(world.TenantId, returnId, Guid.NewGuid(), "POS_SALE",
                Guid.NewGuid(), storeId, Guid.NewGuid(), 1m, 0m,
                new[] { new ReturnLineItem(returnedSku, 2m, 2m, 0m, "GOOD") },
                DateTimeOffset.UtcNow));

        result.IsFailure.Should().BeTrue();
        var balance = world.Balance(returnedSku, storeId, world.TenantId);
        balance.PhysicalQty.Should().Be(2m);
        balance.QuarantinedQty.Should().Be(2m); // disposition not half-applied
        world.Db.Ledger.Should().NotContain(l => l.MovementType == InventoryLedger.Out);
    }

    [Fact]
    public async Task L10_ReturnRefunded_DispositionsReturned_MoneyUntouched_RedeliveryNoOp()
    {
        var world = new World();
        var skuId = Guid.NewGuid();
        var storeId = Guid.NewGuid();
        var returnId = Guid.NewGuid();
        await world.ReturnReceivedHandler().HandleAsync(
            ReceivedEvent(world.TenantId, returnId, storeId,
                new ReturnLineItem(skuId, 10m, 0m, 0m, "DAMAGED")));
        var evt = new ReturnRefunded(world.TenantId, returnId, Guid.NewGuid(),
            "POS_SALE", Guid.NewGuid(), storeId, 330m, "UPI",
            new[] { new ReturnLineItem(skuId, 10m, 7m, 3m, "DAMAGED") },
            DateTimeOffset.UtcNow);

        var result = await world.ReturnRefundedHandler().HandleAsync(evt);
        var redelivery = await world.ReturnRefundedHandler().HandleAsync(evt);

        result.IsSuccess.Should().BeTrue();
        redelivery.IsSuccess.Should().BeTrue();
        var balance = world.Balance(skuId, storeId, world.TenantId);
        balance.PhysicalQty.Should().Be(7m);
        balance.QuarantinedQty.Should().Be(0m); // no stranded quarantine
        balance.Available().Should().Be(7m);
        world.Db.Ledger.Should().ContainSingle(
            l => l.DocumentType == "QUARANTINE_DISPOSAL" && l.Qty == 3m
                && l.DocumentId == returnId);
    }

    [Fact]
    public async Task L10_ReturnRefunded_NoLines_Fails_NotSilentSkip()
    {
        // A stale pre-2026-12-19 payload deserializes with Lines null: the
        // disposition is unknown, so the leg must fail (nack), never skip.
        var world = new World();
        var evt = new ReturnRefunded(world.TenantId, Guid.NewGuid(), Guid.NewGuid(),
            "POS_SALE", Guid.NewGuid(), Guid.NewGuid(), 100m, "CASH", null!,
            DateTimeOffset.UtcNow);

        var result = await world.ReturnRefundedHandler().HandleAsync(evt);

        result.IsFailure.Should().BeTrue();
        world.Db.Balances.Should().BeEmpty();
    }

    // ------------------------------------------------------------------
    // Integration pass L11–L13 consumers (2026-12-19).
    // ------------------------------------------------------------------

    [Fact]
    public async Task L11_SupplierReturnCompleted_PostsOutOfGrnStore_AndRedeliveryIsNoOp()
    {
        var world = new World();
        var (skuId, storeId) = world.SeedStock(10m, tenantId: world.TenantId);
        var supplierReturnId = Guid.NewGuid();
        var evt = new ProcurementSupplierReturnCompleted(world.TenantId, supplierReturnId,
            Guid.NewGuid(), storeId, skuId, 4m, DateTimeOffset.UtcNow);

        var result = await world.ProcurementSupplierReturnCompletedHandler().HandleAsync(evt);
        var redelivery = await world.ProcurementSupplierReturnCompletedHandler().HandleAsync(evt);

        result.IsSuccess.Should().BeTrue();
        redelivery.IsSuccess.Should().BeTrue();
        world.Balance(skuId, storeId, world.TenantId).PhysicalQty.Should().Be(6m);
        var row = world.Db.Ledger.Should().ContainSingle(
            l => l.DocumentType == "SUPPLIER_RETURN").Subject;
        row.MovementType.Should().Be(InventoryLedger.Out);
        row.DocumentId.Should().Be(supplierReturnId);
        row.StoreId.Should().Be(storeId);
        row.Qty.Should().Be(4m);
        row.TenantId.Should().Be(world.TenantId);
        world.Outbox.Written.Should().BeEmpty(); // mirrors Procurement's own event
    }

    [Fact]
    public async Task L11_SupplierReturnCompleted_InsufficientStock_Fails_NothingPosted()
    {
        var world = new World();
        var (skuId, storeId) = world.SeedStock(2m, tenantId: world.TenantId);
        var evt = new ProcurementSupplierReturnCompleted(world.TenantId, Guid.NewGuid(),
            Guid.NewGuid(), storeId, skuId, 5m, DateTimeOffset.UtcNow);

        var result = await world.ProcurementSupplierReturnCompletedHandler().HandleAsync(evt);

        result.IsFailure.Should().BeTrue();
        world.Balance(skuId, storeId, world.TenantId).PhysicalQty.Should().Be(2m);
        world.Db.Ledger.Should().NotContain(l => l.DocumentType == "SUPPLIER_RETURN");
    }

    [Fact]
    public async Task L11_SupplierReturnCompleted_NoStore_Fails_NotSilentSkip()
    {
        // A stale pre-2026-12-19 payload deserializes with StoreId empty:
        // the store is unknown, so the leg must fail (nack), never guess.
        var world = new World();
        var (skuId, storeId) = world.SeedStock(10m, tenantId: world.TenantId);
        var evt = new ProcurementSupplierReturnCompleted(world.TenantId, Guid.NewGuid(),
            Guid.NewGuid(), Guid.Empty, skuId, 4m, DateTimeOffset.UtcNow);

        var result = await world.ProcurementSupplierReturnCompletedHandler().HandleAsync(evt);

        result.IsFailure.Should().BeTrue();
        world.Balance(skuId, storeId, world.TenantId).PhysicalQty.Should().Be(10m);
        world.Db.Ledger.Should().NotContain(l => l.DocumentType == "SUPPLIER_RETURN");
    }

    [Fact]
    public async Task L12L13_TransferDispatchAndReceipt_MoveStock_AndRedeliveryIsNoOp()
    {
        var world = new World();
        var fromStore = Guid.NewGuid();
        var toStore = Guid.NewGuid();
        var (skuId, _) = world.SeedStock(10m, storeId: fromStore, tenantId: world.TenantId);
        var transferId = Guid.NewGuid();
        var dispatched = new WarehouseStockTransferDispatched(world.TenantId, transferId,
            "TRF-1", fromStore, toStore,
            new[] { new WarehouseStockTransferDispatchedLineItem(skuId, 10m) },
            DateTimeOffset.UtcNow);
        var received = new WarehouseStockTransferReceived(world.TenantId, transferId,
            "TRF-1", fromStore, toStore,
            new[] { new WarehouseStockTransferReceivedLineItem(skuId, 10m) },
            DateTimeOffset.UtcNow);

        var dispatchResult = await world.WarehouseStockTransferDispatchedHandler()
            .HandleAsync(dispatched);
        // In transit: out of the source, not yet in the destination.
        world.Balance(skuId, fromStore, world.TenantId).PhysicalQty.Should().Be(0m);
        var receiveResult = await world.WarehouseStockTransferReceivedHandler()
            .HandleAsync(received);
        var dispatchRedelivery = await world.WarehouseStockTransferDispatchedHandler()
            .HandleAsync(dispatched);
        var receiveRedelivery = await world.WarehouseStockTransferReceivedHandler()
            .HandleAsync(received);

        dispatchResult.IsSuccess.Should().BeTrue();
        receiveResult.IsSuccess.Should().BeTrue();
        dispatchRedelivery.IsSuccess.Should().BeTrue();
        receiveRedelivery.IsSuccess.Should().BeTrue();
        world.Balance(skuId, fromStore, world.TenantId).PhysicalQty.Should().Be(0m);
        world.Balance(skuId, toStore, world.TenantId).PhysicalQty.Should().Be(10m);
        var outRow = world.Db.Ledger.Should().ContainSingle(
            l => l.MovementType == InventoryLedger.TransferOut).Subject;
        outRow.DocumentType.Should().Be("TRANSFER");
        outRow.DocumentId.Should().Be(transferId);
        outRow.DocumentNumber.Should().Be("TRF-1");
        outRow.StoreId.Should().Be(fromStore);
        outRow.Qty.Should().Be(10m);
        var inRow = world.Db.Ledger.Should().ContainSingle(
            l => l.MovementType == InventoryLedger.TransferIn).Subject;
        inRow.DocumentType.Should().Be("TRANSFER");
        inRow.DocumentId.Should().Be(transferId);
        inRow.DocumentNumber.Should().Be("TRF-1");
        inRow.StoreId.Should().Be(toStore);
        inRow.Qty.Should().Be(10m);
        world.Outbox.Written.Should().BeEmpty(); // mirrors Warehouse's own events
    }

    [Fact]
    public async Task L12L13_ShortReceipt_DifferenceInNeitherStore()
    {
        // Sent 10, received 8: source −10, destination +8, and the missing
        // 2 are in neither store until Exceptions resolves the shortfall —
        // Inventory holds no in-transit balance to park them in.
        var world = new World();
        var fromStore = Guid.NewGuid();
        var toStore = Guid.NewGuid();
        var (skuId, _) = world.SeedStock(10m, storeId: fromStore, tenantId: world.TenantId);
        var transferId = Guid.NewGuid();

        await world.WarehouseStockTransferDispatchedHandler().HandleAsync(
            new WarehouseStockTransferDispatched(world.TenantId, transferId, "TRF-2",
                fromStore, toStore,
                new[] { new WarehouseStockTransferDispatchedLineItem(skuId, 10m) },
                DateTimeOffset.UtcNow));
        var result = await world.WarehouseStockTransferReceivedHandler().HandleAsync(
            new WarehouseStockTransferReceived(world.TenantId, transferId, "TRF-2",
                fromStore, toStore,
                new[] { new WarehouseStockTransferReceivedLineItem(skuId, 8m) },
                DateTimeOffset.UtcNow));

        result.IsSuccess.Should().BeTrue();
        world.Balance(skuId, fromStore, world.TenantId).PhysicalQty.Should().Be(0m);
        world.Balance(skuId, toStore, world.TenantId).PhysicalQty.Should().Be(8m);
        world.Db.Ledger.Should().ContainSingle(
            l => l.MovementType == InventoryLedger.TransferIn && l.Qty == 8m);
    }

    [Fact]
    public async Task L12_Dispatch_DuplicateSkus_AggregatedIntoOneRow()
    {
        var world = new World();
        var fromStore = Guid.NewGuid();
        var (skuId, _) = world.SeedStock(10m, storeId: fromStore, tenantId: world.TenantId);

        var result = await world.WarehouseStockTransferDispatchedHandler().HandleAsync(
            new WarehouseStockTransferDispatched(world.TenantId, Guid.NewGuid(), "TRF-3",
                fromStore, Guid.NewGuid(),
                new[]
                {
                    new WarehouseStockTransferDispatchedLineItem(skuId, 4m),
                    new WarehouseStockTransferDispatchedLineItem(skuId, 6m),
                },
                DateTimeOffset.UtcNow));

        result.IsSuccess.Should().BeTrue();
        world.Balance(skuId, fromStore, world.TenantId).PhysicalQty.Should().Be(0m);
        world.Db.Ledger.Should().ContainSingle(
            l => l.MovementType == InventoryLedger.TransferOut && l.Qty == 10m);
    }

    [Fact]
    public async Task L13_Receipt_DuplicateSkus_Aggregated_ZeroLinePostsNothing()
    {
        var world = new World();
        var toStore = Guid.NewGuid();
        var skuId = Guid.NewGuid();
        var zeroSkuId = Guid.NewGuid();

        var result = await world.WarehouseStockTransferReceivedHandler().HandleAsync(
            new WarehouseStockTransferReceived(world.TenantId, Guid.NewGuid(), "TRF-4",
                Guid.NewGuid(), toStore,
                new[]
                {
                    new WarehouseStockTransferReceivedLineItem(skuId, 3m),
                    new WarehouseStockTransferReceivedLineItem(skuId, 5m),
                    new WarehouseStockTransferReceivedLineItem(zeroSkuId, 0m),
                },
                DateTimeOffset.UtcNow));

        result.IsSuccess.Should().BeTrue();
        world.Balance(skuId, toStore, world.TenantId).PhysicalQty.Should().Be(8m);
        world.Db.Ledger.Should().ContainSingle(
            l => l.MovementType == InventoryLedger.TransferIn && l.Qty == 8m);
        world.Db.Balances.Should().NotContain(b => b.SkuId == zeroSkuId);
    }

    [Fact]
    public async Task L12_Dispatch_OneLineInsufficient_Fails_NothingPosted()
    {
        // Every line is validated before any movement: the stocked SKU must
        // not leave when a second line cannot be covered.
        var world = new World();
        var fromStore = Guid.NewGuid();
        var (skuId, _) = world.SeedStock(10m, storeId: fromStore, tenantId: world.TenantId);
        var shortSkuId = Guid.NewGuid();
        world.SeedStock(1m, skuId: shortSkuId, storeId: fromStore, tenantId: world.TenantId);

        var result = await world.WarehouseStockTransferDispatchedHandler().HandleAsync(
            new WarehouseStockTransferDispatched(world.TenantId, Guid.NewGuid(), "TRF-5",
                fromStore, Guid.NewGuid(),
                new[]
                {
                    new WarehouseStockTransferDispatchedLineItem(skuId, 5m),
                    new WarehouseStockTransferDispatchedLineItem(shortSkuId, 5m),
                },
                DateTimeOffset.UtcNow));

        result.IsFailure.Should().BeTrue();
        world.Balance(skuId, fromStore, world.TenantId).PhysicalQty.Should().Be(10m);
        world.Balance(shortSkuId, fromStore, world.TenantId).PhysicalQty.Should().Be(1m);
        world.Db.Ledger.Should().NotContain(
            l => l.MovementType == InventoryLedger.TransferOut);
    }

    [Fact]
    public async Task L12L13_NoLines_Fail_NotSilentSkip()
    {
        // Stale pre-2026-12-19 payloads deserialize with Lines null: the
        // movement is unknown, so both legs must fail (nack), never skip.
        var world = new World();
        var fromStore = Guid.NewGuid();
        var toStore = Guid.NewGuid();
        var (skuId, _) = world.SeedStock(10m, storeId: fromStore, tenantId: world.TenantId);

        var dispatch = await world.WarehouseStockTransferDispatchedHandler().HandleAsync(
            new WarehouseStockTransferDispatched(world.TenantId, Guid.NewGuid(), "TRF-6",
                fromStore, toStore, null!, DateTimeOffset.UtcNow));
        var receipt = await world.WarehouseStockTransferReceivedHandler().HandleAsync(
            new WarehouseStockTransferReceived(world.TenantId, Guid.NewGuid(), "TRF-6",
                fromStore, toStore, null!, DateTimeOffset.UtcNow));

        dispatch.IsFailure.Should().BeTrue();
        receipt.IsFailure.Should().BeTrue();
        world.Balance(skuId, fromStore, world.TenantId).PhysicalQty.Should().Be(10m);
        world.Db.Ledger.Should().NotContain(l => l.DocumentType == "TRANSFER");
    }


    // ------------------------------------------------------------------
    // Leg reconciliation (S-E1.9): stock <-> ledger, holds, adjustments.
    // ------------------------------------------------------------------

    [Fact]
    public async Task ReconcileStock_CleanStock_ZeroBreaks()
    {
        var world = new World();
        var (skuId, storeId) = world.SeedStock(10m);
        await world.SeedReservationAsync(skuId, storeId, 3m);
        await world.SeedApprovedAllocationAsync(skuId, storeId, Guid.NewGuid(), 2m);

        var result = await world.ReconcileStockHandler().Handle(
            new ReconcileStockQuery(null, null), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.CheckedPairs.Should().Be(1);
        result.Value.BreakCount.Should().Be(0);
        result.Value.Breaks.Should().BeEmpty();
    }

    [Fact]
    public async Task ReconcileStock_LedgerWithoutBalanceMove_SeededBreakDetected()
    {
        var world = new World();
        var (skuId, storeId) = world.SeedStock(10m);
        // Seeded break: a ledger IN with no matching balance move.
        world.SeedLedgerRow(skuId, storeId, "GRN", Guid.NewGuid(), null,
            InventoryLedger.In, 5m, null);

        var result = await world.ReconcileStockHandler().Handle(
            new ReconcileStockQuery(null, null), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.BreakCount.Should().Be(1);
        var row = result.Value.Breaks.Single();
        row.SkuId.Should().Be(skuId);
        row.StoreId.Should().Be(storeId);
        row.PhysicalQty.Should().Be(10m);
        row.LedgerProjectedQty.Should().Be(15m);
        row.DiscrepancyQty.Should().Be(-5m);
        row.Breaks.Should().Contain(ReconcileStockQueryHandler.PhysicalVsLedger);
    }

    [Fact]
    public async Task ReconcileStock_BalanceMoveWithoutLedger_SeededBreakDetected()
    {
        var world = new World();
        var (skuId, storeId) = world.SeedStock(10m);
        // Seeded break the other way: physical moved, ledger did not.
        world.Balance(skuId, storeId).Receive(4m).IsSuccess.Should().BeTrue();

        var result = await world.ReconcileStockHandler().Handle(
            new ReconcileStockQuery(storeId, skuId), CancellationToken.None);

        result.Value!.BreakCount.Should().Be(1);
        result.Value.Breaks.Single().DiscrepancyQty.Should().Be(4m);
    }

    [Fact]
    public async Task ReconcileStock_ReservedBucketDrift_Detected()
    {
        var world = new World();
        var (skuId, storeId) = world.SeedStock(10m);
        await world.SeedReservationAsync(skuId, storeId, 3m);
        // Bucket lifted without releasing the reservation document.
        world.Balance(skuId, storeId).ReleaseReserved(3m).IsSuccess.Should().BeTrue();

        var result = await world.ReconcileStockHandler().Handle(
            new ReconcileStockQuery(null, null), CancellationToken.None);

        var row = result.Value!.Breaks.Single();
        row.ReservedQty.Should().Be(0m);
        row.ReservationsRemainingQty.Should().Be(3m);
        row.Breaks.Should().Contain(ReconcileStockQueryHandler.ReservedVsReservations);
    }

    [Fact]
    public async Task ReconcileStock_SignedAdjustment_RecoveredFromSourceDocument_Clean()
    {
        var world = new World();
        var (skuId, storeId) = world.SeedStock(10m);
        // A -3 adjustment as PostAdjustment writes it: balance down 3,
        // ledger ADJUSTMENT row with positive qty 3, sign only on the
        // StockAdjustment document.
        var adjustment = StockAdjustment.Create(skuId, storeId, -3m, "DAMAGE").Value!;
        world.Adjustments.Add(adjustment);
        world.Balance(skuId, storeId).Adjust(-3m).IsSuccess.Should().BeTrue();
        world.SeedLedgerRow(skuId, storeId, "ADJUSTMENT", adjustment.Id, null,
            InventoryLedger.Adjustment, 3m, null);

        var result = await world.ReconcileStockHandler().Handle(
            new ReconcileStockQuery(null, null), CancellationToken.None);

        result.Value!.BreakCount.Should().Be(0);
    }

    [Fact]
    public async Task ReconcileStock_CycleCountVariance_RecoveredFromLines_Clean()
    {
        var world = new World();
        var (skuId, storeId) = world.SeedStock(10m);
        var count = CycleCount.Create(storeId, new DateOnly(2026, 12, 19), null).Value!;
        world.Counts.Add(count);
        world.CountLines.Add(CycleCountLine.Create(count.Id, skuId, 10m, 8m).Value!);
        world.Balance(skuId, storeId).Adjust(-2m).IsSuccess.Should().BeTrue();
        world.SeedLedgerRow(skuId, storeId, "CYCLE_COUNT", count.Id, null,
            InventoryLedger.Adjustment, 2m, null);

        var result = await world.ReconcileStockHandler().Handle(
            new ReconcileStockQuery(null, null), CancellationToken.None);

        result.Value!.BreakCount.Should().Be(0);
    }

    [Fact]
    public async Task ReconcileStock_UnresolvableAdjustment_ReportedNeverClean()
    {
        var world = new World();
        var (skuId, storeId) = world.SeedStock(10m);
        // ADJUSTMENT row pointing at a document that does not exist: the
        // direction cannot be proven, so the pair must not read clean.
        world.SeedLedgerRow(skuId, storeId, "ADJUSTMENT", Guid.NewGuid(), null,
            InventoryLedger.Adjustment, 3m, null);

        var result = await world.ReconcileStockHandler().Handle(
            new ReconcileStockQuery(null, null), CancellationToken.None);

        var row = result.Value!.Breaks.Single();
        row.UnresolvedAdjustmentQty.Should().Be(3m);
        row.Breaks.Should().Contain(ReconcileStockQueryHandler.UnresolvedAdjustment);
    }

    [Fact]
    public async Task ReconcileStock_LedgerOnlyPair_MissingBalanceDetected()
    {
        var world = new World();
        var skuId = Guid.NewGuid();
        var storeId = Guid.NewGuid();
        world.SeedLedgerRow(skuId, storeId, "GRN", Guid.NewGuid(), null,
            InventoryLedger.In, 7m, null);

        var result = await world.ReconcileStockHandler().Handle(
            new ReconcileStockQuery(null, null), CancellationToken.None);

        var row = result.Value!.Breaks.Single();
        row.HasBalance.Should().BeFalse();
        row.Breaks.Should().Contain(ReconcileStockQueryHandler.MissingBalance);
        row.Breaks.Should().Contain(ReconcileStockQueryHandler.PhysicalVsLedger);
    }

    // ------------------------------------------------------------------
    // World + fakes.
    // ------------------------------------------------------------------

    private sealed class World
    {
        public FakeDatabase Db { get; } = new();
        public Guid TenantId { get; } = Guid.NewGuid();
        public RecordingOutboxWriter Outbox { get; } = new();
        public FakeUnitOfWork Uow { get; } = new();
        public FakeInboxStore Inbox { get; } = new();

        public FakeBatchRepository Batches { get; }
        public FakeInventoryLedgerRepository Ledger { get; }
        public FakeStockBalanceRepository Balances { get; }
        public FakeStockReservationRepository Reservations { get; }
        public FakeStockAllocationRepository Allocations { get; }
        public FakeStockAdjustmentRepository Adjustments { get; }
        public FakeCycleCountRepository Counts { get; }
        public FakeCycleCountLineRepository CountLines { get; }
        public FakeReasonCodeRepository ReasonCodes { get; }

        public StockPostingService Posting { get; }

        public World()
        {
            Batches = new FakeBatchRepository(Db.Batches);
            Ledger = new FakeInventoryLedgerRepository(Db.Ledger);
            Balances = new FakeStockBalanceRepository(Db.Balances);
            Reservations = new FakeStockReservationRepository(Db.Reservations);
            Allocations = new FakeStockAllocationRepository(Db.Allocations);
            Adjustments = new FakeStockAdjustmentRepository(Db.Adjustments);
            Counts = new FakeCycleCountRepository(Db.Counts);
            CountLines = new FakeCycleCountLineRepository(Db.CountLines);
            ReasonCodes = new FakeReasonCodeRepository(Db.ReasonCodes);
            Posting = new StockPostingService(Ledger, Balances);
        }

        public ITenantProvider Tenant => new FixedTenantProvider(TenantId);

        // -- handler factories -------------------------------------------

        public CreateBatchCommandHandler CreateBatchHandler() => new(Batches, Uow);
        public UpdateBatchStatusCommandHandler UpdateBatchStatusHandler() => new(Batches, Uow);
        public DeleteBatchCommandHandler DeleteBatchHandler() => new(Batches, Ledger, Uow);

        public CreateReservationCommandHandler CreateReservationHandler() =>
            new(Reservations, Posting, Uow, Outbox, Tenant);
        public ReleaseReservationCommandHandler ReleaseReservationHandler() =>
            new(Reservations, Balances, Uow, Outbox, Tenant);
        public ConsumeReservationCommandHandler ConsumeReservationHandler() =>
            new(Reservations, Balances, Posting, Uow, Outbox, Tenant);
        public ExpireReservationsCommandHandler ExpireReservationsHandler() =>
            new(Reservations, Balances, Uow, Outbox, Tenant);

        public CreateAllocationCommandHandler CreateAllocationHandler() =>
            new(Allocations, Posting, Uow);
        public ApproveAllocationCommandHandler ApproveAllocationHandler() =>
            new(Allocations, Balances, Uow);
        public CompleteAllocationCommandHandler CompleteAllocationHandler() =>
            new(Allocations, Balances, Posting, Uow, Outbox, Tenant);
        public CancelAllocationCommandHandler CancelAllocationHandler() =>
            new(Allocations, Balances, Uow);

        public CreateAdjustmentCommandHandler CreateAdjustmentHandler() =>
            new(Adjustments, ReasonCodes, Uow);
        public SubmitAdjustmentForApprovalCommandHandler SubmitAdjustmentHandler() =>
            new(Adjustments, Uow);
        public ApproveAdjustmentCommandHandler ApproveAdjustmentHandler() =>
            new(Adjustments, Uow);
        public RejectAdjustmentCommandHandler RejectAdjustmentHandler() =>
            new(Adjustments, Uow);
        public PostAdjustmentCommandHandler PostAdjustmentHandler() =>
            new(Adjustments, Posting, Uow, Outbox, Tenant);

        public CreateCycleCountCommandHandler CreateCycleCountHandler() => new(Counts, Uow);
        public StartCycleCountCommandHandler StartCycleCountHandler() => new(Counts, Uow);
        public AddCycleCountLineCommandHandler AddCycleCountLineHandler() =>
            new(Counts, CountLines, Uow);
        public CompleteCycleCountCommandHandler CompleteCycleCountHandler() => new(Counts, Uow);
        public PostCycleCountCommandHandler PostCycleCountHandler() =>
            new(Counts, CountLines, Posting, Uow, Outbox, Tenant);

        public CreateReasonCodeCommandHandler CreateReasonCodeHandler() => new(ReasonCodes, Uow);
        public UpdateReasonCodeCommandHandler UpdateReasonCodeHandler() => new(ReasonCodes, Uow);
        public DeleteReasonCodeCommandHandler DeleteReasonCodeHandler() =>
            new(ReasonCodes, Adjustments, Uow);

        public TransferStockCommandHandler TransferStockHandler() =>
            new(Ledger, Balances, Posting, Uow, Outbox, Tenant);
        public QuarantineStockCommandHandler QuarantineStockHandler() =>
            new(ReasonCodes, Posting, Uow, Outbox, Tenant);
        public ReleaseQuarantineCommandHandler ReleaseQuarantineHandler() =>
            new(Balances, Uow, Outbox, Tenant);
        public DisposeQuarantinedStockCommandHandler DisposeQuarantinedStockHandler() =>
            new(ReasonCodes, Posting, Uow, Outbox, Tenant);

        public GetBatchByIdQueryHandler GetBatchByIdHandler() => new(Batches);
        public ListBatchesQueryHandler ListBatchesHandler() => new(Batches);
        public GetLedgerEntryByIdQueryHandler GetLedgerEntryByIdHandler() => new(Ledger);
        public ListLedgerEntriesQueryHandler ListLedgerEntriesHandler() => new(Ledger);
        public GetStockBalanceQueryHandler GetStockBalanceHandler() => new(Balances);
        public GetAvailableToPromiseQueryHandler GetAvailableToPromiseHandler() => new(Balances);
        public ListStockBalancesQueryHandler ListStockBalancesHandler() => new(Balances);
        public GetReservationByIdQueryHandler GetReservationByIdHandler() => new(Reservations);
        public ListReservationsQueryHandler ListReservationsHandler() => new(Reservations);
        public GetAllocationByIdQueryHandler GetAllocationByIdHandler() => new(Allocations);
        public ListAllocationsQueryHandler ListAllocationsHandler() => new(Allocations);
        public GetAdjustmentByIdQueryHandler GetAdjustmentByIdHandler() => new(Adjustments);
        public ListAdjustmentsQueryHandler ListAdjustmentsHandler() => new(Adjustments);
        public GetCycleCountByIdQueryHandler GetCycleCountByIdHandler() => new(Counts);
        public ListCycleCountsQueryHandler ListCycleCountsHandler() => new(Counts);
        public ListCycleCountLinesQueryHandler ListCycleCountLinesHandler() => new(CountLines);
        public ReconcileStockQueryHandler ReconcileStockHandler() =>
            new(Balances, Ledger, Reservations, Allocations, Adjustments, CountLines);
        public GetReasonCodeByIdQueryHandler GetReasonCodeByIdHandler() => new(ReasonCodes);
        public ListReasonCodesQueryHandler ListReasonCodesHandler() => new(ReasonCodes);

        public ProcurementGoodsReceivedHandler ProcurementGoodsReceivedHandler() =>
            new(Inbox, Posting, Uow, Outbox);
        public ProductionReceiptPostedHandler ProductionReceiptPostedHandler() =>
            new(Inbox, Posting, Uow, Outbox);
        public ProductionRawMaterialIssuedHandler ProductionRawMaterialIssuedHandler() =>
            new(Inbox, Posting, Uow);
        public PosSaleCompletedHandler PosSaleCompletedHandler() =>
            new(Inbox, Balances, Posting, Uow);
        public PosSaleVoidedHandler PosSaleVoidedHandler() =>
            new(Inbox, Posting, Uow);
        public OrderConfirmedHandler OrderConfirmedHandler() =>
            new(Inbox, Reservations, Posting, Uow, Outbox);
        public OrderCancelledHandler OrderCancelledHandler() =>
            new(Inbox, Reservations, Balances, Uow, Outbox);
        public OrderFulfilmentDispatchedHandler OrderFulfilmentDispatchedHandler() =>
            new(Inbox, Reservations, Balances, Posting, Uow, Outbox);
        public ReturnReceivedHandler ReturnReceivedHandler() =>
            new(Inbox, Balances, Posting, Uow, Outbox);
        public ReturnRestockedHandler ReturnRestockedHandler() =>
            new(Inbox, Balances, Posting, Uow, Outbox);
        public ReturnDisposedHandler ReturnDisposedHandler() =>
            new(Inbox, Balances, Posting, Uow, Outbox);
        public ReturnExchangedHandler ReturnExchangedHandler() =>
            new(Inbox, Balances, Posting, Uow, Outbox);
        public ReturnRefundedHandler ReturnRefundedHandler() =>
            new(Inbox, Balances, Posting, Uow, Outbox);
        public ProcurementSupplierReturnCompletedHandler ProcurementSupplierReturnCompletedHandler() =>
            new(Inbox, Balances, Posting, Uow);
        public WarehouseStockTransferDispatchedHandler WarehouseStockTransferDispatchedHandler() =>
            new(Inbox, Balances, Posting, Uow);
        public WarehouseStockTransferReceivedHandler WarehouseStockTransferReceivedHandler() =>
            new(Inbox, Posting, Uow);

        // -- seeds ---------------------------------------------------------

        /// <summary>
        /// Seeds physical stock via the real posting service (ledger IN row +
        /// balance up), the way a GRN would. Returns the (SKU, store) pair.
        /// </summary>
        public (Guid SkuId, Guid StoreId) SeedStock(decimal qty,
            Guid? skuId = null, Guid? storeId = null, Guid? tenantId = null)
        {
            var sku = skuId ?? Guid.NewGuid();
            var store = storeId ?? Guid.NewGuid();
            var row = Posting.PostInAsync(sku, store, "SEED", Guid.NewGuid(), null, qty,
                null, null, null, CancellationToken.None, tenantId).GetAwaiter().GetResult();
            if (row.IsFailure)
            {
                throw new InvalidOperationException(
                    $"Test seed failed: {row.Error!.Code} — {row.Error.Message}");
            }

            if (tenantId.HasValue)
            {
                row.Value!.TenantId = tenantId.Value;
            }

            return (sku, store);
        }

        public StockBalance Balance(Guid skuId, Guid storeId, Guid? tenantId = null)
        {
            var balance = tenantId.HasValue
                ? Db.Balances.FirstOrDefault(b => b.SkuId == skuId && b.StoreId == storeId
                    && b.TenantId == tenantId.Value)
                : Db.Balances.FirstOrDefault(b => b.SkuId == skuId && b.StoreId == storeId);
            return balance ?? throw new InvalidOperationException(
                $"No balance seeded for SKU {skuId} at store {storeId}.");
        }

        public InventoryLedger SeedLedgerRow(Guid skuId, Guid storeId, string documentType,
            Guid documentId, string? documentNumber, string movementType, decimal qty,
            Guid? batchId)
        {
            var row = InventoryLedger.Create(skuId, storeId, documentType, documentId,
                documentNumber, movementType, qty, null, batchId, null).Value!;
            Ledger.Add(row);
            return row;
        }

        public Batch SeedBatch(Guid skuId, string batchCode)
        {
            var batch = Batch.Create(skuId, batchCode, null, null).Value!;
            Batches.Add(batch);
            return batch;
        }

        public ReasonCode SeedReasonCode(string code, string category, string? description = null)
        {
            var reason = ReasonCode.Create(code, category, description).Value!;
            ReasonCodes.Add(reason);
            return reason;
        }

        public async Task<StockReservationResponse> SeedReservationAsync(Guid skuId, Guid storeId,
            decimal qty, string sourceType = StockReservation.Pos, Guid? sourceId = null,
            DateTimeOffset? expiresAt = null)
        {
            var result = await CreateReservationHandler().Handle(
                new CreateReservationCommand(new CreateReservationRequest(skuId, storeId,
                    sourceType, sourceId ?? Guid.NewGuid(), qty, expiresAt)),
                CancellationToken.None);
            if (result.IsFailure)
            {
                throw new InvalidOperationException(
                    $"Test seed failed: {result.Error!.Code} — {result.Error.Message}");
            }

            return result.Value!;
        }

        /// <summary>
        /// The domain factory rejects an expiry in the past, so a due
        /// reservation is seeded with a future expiry and then rewound with
        /// reflection — the only way to build one the sweep must expire.
        /// </summary>
        public void SetReservationExpiry(StockReservationResponse reservation, DateTimeOffset expiresAt)
        {
            var entity = Db.Reservations.First(r => r.Id == reservation.Id);
            var prop = typeof(StockReservation).GetProperty(nameof(StockReservation.ExpiresAt))!;
            prop.GetSetMethod(nonPublic: true)!.Invoke(entity, new object?[] { expiresAt });
        }

        public async Task<StockAllocationResponse> SeedAllocationAsync(Guid skuId, Guid fromStoreId,
            Guid? toStoreId, decimal qty)
        {
            var result = await CreateAllocationHandler().Handle(
                new CreateAllocationCommand(new CreateAllocationRequest(skuId, fromStoreId,
                    toStoreId, null, qty, null)),
                CancellationToken.None);
            if (result.IsFailure)
            {
                throw new InvalidOperationException(
                    $"Test seed failed: {result.Error!.Code} — {result.Error.Message}");
            }

            return result.Value!;
        }

        public async Task<StockAllocationResponse> SeedApprovedAllocationAsync(Guid skuId,
            Guid fromStoreId, Guid? toStoreId, decimal qty)
        {
            var allocation = await SeedAllocationAsync(skuId, fromStoreId, toStoreId, qty);
            var approved = await ApproveAllocationHandler().Handle(
                new ApproveAllocationCommand(allocation.Id), CancellationToken.None);
            if (approved.IsFailure)
            {
                throw new InvalidOperationException(
                    $"Test seed failed: {approved.Error!.Code} — {approved.Error.Message}");
            }

            return approved.Value!;
        }

        public async Task<StockAdjustmentResponse> SeedApprovedAdjustmentAsync(Guid skuId,
            Guid storeId, decimal qtyDelta)
        {
            SeedReasonCodeIfMissing("RC-ADJ-01", ReasonCode.Adjustment);
            var created = await CreateAdjustmentHandler().Handle(
                new CreateAdjustmentCommand(new CreateAdjustmentRequest(skuId, storeId,
                    qtyDelta, "RC-ADJ-01")),
                CancellationToken.None);
            if (created.IsFailure)
            {
                throw new InvalidOperationException(
                    $"Test seed failed: {created.Error!.Code} — {created.Error.Message}");
            }

            var submitted = await SubmitAdjustmentHandler().Handle(
                new SubmitAdjustmentForApprovalCommand(created.Value!.Id), CancellationToken.None);
            if (submitted.IsFailure)
            {
                throw new InvalidOperationException(
                    $"Test seed failed: {submitted.Error!.Code} — {submitted.Error.Message}");
            }

            var approved = await ApproveAdjustmentHandler().Handle(
                new ApproveAdjustmentCommand(created.Value!.Id, Guid.NewGuid()),
                CancellationToken.None);
            if (approved.IsFailure)
            {
                throw new InvalidOperationException(
                    $"Test seed failed: {approved.Error!.Code} — {approved.Error.Message}");
            }

            return approved.Value!;
        }

        public async Task<CycleCountResponse> SeedInProgressCountAsync(Guid storeId)
        {
            var created = await CreateCycleCountHandler().Handle(
                new CreateCycleCountCommand(new CreateCycleCountRequest(storeId, Today, null)),
                CancellationToken.None);
            if (created.IsFailure)
            {
                throw new InvalidOperationException(
                    $"Test seed failed: {created.Error!.Code} — {created.Error.Message}");
            }

            var started = await StartCycleCountHandler().Handle(
                new StartCycleCountCommand(created.Value!.Id), CancellationToken.None);
            if (started.IsFailure)
            {
                throw new InvalidOperationException(
                    $"Test seed failed: {started.Error!.Code} — {started.Error.Message}");
            }

            return started.Value!;
        }

        private void SeedReasonCodeIfMissing(string code, string category)
        {
            if (!Db.ReasonCodes.Any(r => r.Code == code))
            {
                SeedReasonCode(code, category);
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
    public List<Batch> Batches { get; } = new();
    public List<InventoryLedger> Ledger { get; } = new();
    public List<StockBalance> Balances { get; } = new();
    public List<StockReservation> Reservations { get; } = new();
    public List<StockAllocation> Allocations { get; } = new();
    public List<StockAdjustment> Adjustments { get; } = new();
    public List<CycleCount> Counts { get; } = new();
    public List<CycleCountLine> CountLines { get; } = new();
    public List<ReasonCode> ReasonCodes { get; } = new();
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
/// The balance fake also implements the tenant-scoped lookup the stock
/// posting service uses for background consumers (event tenant, not the
/// ambient provider).
/// </summary>
internal sealed class FakeBatchRepository : InMemoryRepository<Batch>, IBatchRepository
{
    public FakeBatchRepository(List<Batch> store) : base(store) { }
    public Task<Batch?> GetForTenantAsync(Guid tenantId, Guid batchId, CancellationToken ct = default)
        => Task.FromResult(Items.FirstOrDefault(b => b.TenantId == tenantId && b.Id == batchId));
}
internal sealed class FakeBatchBalanceRepository : InMemoryRepository<BatchBalance>, IBatchBalanceRepository
{
    public FakeBatchBalanceRepository(List<BatchBalance> store) : base(store) { }
    public Task<BatchBalance?> GetAsync(Guid skuId, Guid storeId, Guid batchId, CancellationToken ct = default)
        => Task.FromResult(Items.FirstOrDefault(b => b.SkuId == skuId && b.StoreId == storeId && b.BatchId == batchId));
    public Task<BatchBalance?> GetForTenantAsync(Guid tenantId, Guid skuId, Guid storeId, Guid batchId, CancellationToken ct = default)
        => Task.FromResult(Items.FirstOrDefault(b => b.TenantId == tenantId && b.SkuId == skuId && b.StoreId == storeId && b.BatchId == batchId));
}
internal sealed class FakeStockValuationRepository : InMemoryRepository<StockValuation>, IStockValuationRepository
{
    public FakeStockValuationRepository(List<StockValuation> store) : base(store) { }
    public Task<StockValuation?> GetAsync(Guid skuId, Guid storeId, CancellationToken ct = default)
        => Task.FromResult(Items.FirstOrDefault(v => v.SkuId == skuId && v.StoreId == storeId));
    public Task<StockValuation?> GetForTenantAsync(Guid tenantId, Guid skuId, Guid storeId, CancellationToken ct = default)
        => Task.FromResult(Items.FirstOrDefault(v => v.TenantId == tenantId && v.SkuId == skuId && v.StoreId == storeId));
}
internal sealed class FakeCogsSnapshotRepository : InMemoryRepository<CogsSnapshot>, ICogsSnapshotRepository
{
    public FakeCogsSnapshotRepository(List<CogsSnapshot> store) : base(store) { }
}
internal sealed class FakeAllocationPolicyRepository : InMemoryRepository<AllocationPolicy>, IAllocationPolicyRepository
{
    public FakeAllocationPolicyRepository(List<AllocationPolicy> store) : base(store) { }
}

internal sealed class FakeInventoryLedgerRepository : InMemoryRepository<InventoryLedger>, IInventoryLedgerRepository
{
    public FakeInventoryLedgerRepository(List<InventoryLedger> store) : base(store)
    {
    }
}

internal sealed class FakeStockBalanceRepository : InMemoryRepository<StockBalance>, IStockBalanceRepository
{
    public FakeStockBalanceRepository(List<StockBalance> store) : base(store)
    {
    }

    public Task<StockBalance?> GetBySkuStoreAsync(Guid skuId, Guid storeId, CancellationToken ct = default)
    {
        var found = Items.FirstOrDefault(b => b.SkuId == skuId && b.StoreId == storeId);
        return Task.FromResult(found);
    }

    public Task<StockBalance?> GetBySkuStoreForTenantAsync(Guid tenantId, Guid skuId, Guid storeId,
        CancellationToken ct = default)
    {
        var found = Items.FirstOrDefault(b => b.TenantId == tenantId && b.SkuId == skuId && b.StoreId == storeId);
        return Task.FromResult(found);
    }
}

internal sealed class FakeStockReservationRepository : InMemoryRepository<StockReservation>, IStockReservationRepository
{
    public FakeStockReservationRepository(List<StockReservation> store) : base(store)
    {
    }
}

internal sealed class FakeStockAllocationRepository : InMemoryRepository<StockAllocation>, IStockAllocationRepository
{
    public FakeStockAllocationRepository(List<StockAllocation> store) : base(store)
    {
    }
}

internal sealed class FakeStockAdjustmentRepository : InMemoryRepository<StockAdjustment>, IStockAdjustmentRepository
{
    public FakeStockAdjustmentRepository(List<StockAdjustment> store) : base(store)
    {
    }
}

internal sealed class FakeCycleCountRepository : InMemoryRepository<CycleCount>, ICycleCountRepository
{
    public FakeCycleCountRepository(List<CycleCount> store) : base(store)
    {
    }
}

internal sealed class FakeCycleCountLineRepository : InMemoryRepository<CycleCountLine>, ICycleCountLineRepository
{
    public FakeCycleCountLineRepository(List<CycleCountLine> store) : base(store)
    {
    }
}

internal sealed class FakeReasonCodeRepository : InMemoryRepository<ReasonCode>, IReasonCodeRepository
{
    public FakeReasonCodeRepository(List<ReasonCode> store) : base(store)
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

/// <summary>
/// In-memory stand-in for <see cref="IInboxStore"/>: records an event id
/// once; a second recording of the same id returns false, exactly like the
/// real EfInboxStore's unique event id.
/// </summary>
internal sealed class FakeInboxStore : IInboxStore
{
    public List<(string EventId, Guid TenantId)> Recorded { get; } = new();

    public Task<bool> TryRecordAsync(string eventId, Guid tenantId, CancellationToken ct = default)
    {
        if (Recorded.Any(r => r.EventId == eventId))
        {
            return Task.FromResult(false);
        }

        Recorded.Add((eventId, tenantId));
        return Task.FromResult(true);
    }
}
