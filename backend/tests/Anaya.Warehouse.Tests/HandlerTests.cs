using System.Linq.Expressions;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using Anaya.Warehouse.Application;
using Anaya.Warehouse.Application.Commands.Picks;
using Anaya.Warehouse.Application.Commands.Putaways;
using Anaya.Warehouse.Application.Commands.StockTransfers;
using Anaya.Warehouse.Application.Commands.StorageLocations;
using Anaya.Warehouse.Application.Commands.Warehouses;
using Anaya.Warehouse.Application.Queries.Picks;
using Anaya.Warehouse.Application.Queries.Putaways;
using Anaya.Warehouse.Application.Queries.StockTransfers;
using Anaya.Warehouse.Application.Queries.StorageLocations;
using Anaya.Warehouse.Application.Queries.Warehouses;
using Anaya.Warehouse.Application.Repositories;
using Anaya.Warehouse.Domain;
using FluentAssertions;
using Xunit;

namespace Anaya.Warehouse.Tests;

/// <summary>
/// Handler tests for the Warehouse service, against hand-written in-memory
/// fake repositories — no Moq, no database. The ValidationBehavior pipeline
/// is NOT exercised here (see ValidatorTests); these tests prove handler
/// logic: duplicate/conflict guards, not-found, wrong-state transitions,
/// line-ownership rules (a line's location must belong to the document's
/// warehouse), transfer idempotency replays, short vs over-receipts, and
/// that every outbox write forwards the entity's real id (the Catalog v1
/// Guid.Empty bug must not recur).
///
/// VERIFIED handler surface (read from Anaya.Warehouse.Application on
/// 2026-12-04 — commands wrap *Request records; handlers take aggregate
/// repository interfaces, never DbSets; there is no stock-posting service —
/// Warehouse owns locations and the physical work, not quantities):
///   Commands (23): CreateWarehouse, UpdateWarehouse, DeleteWarehouse;
///     CreateStorageLocation, UpdateStorageLocation, DeleteStorageLocation;
///     CreatePutaway, StartPutaway, AddPutawayLine, RemovePutawayLine,
///     CompletePutaway; CreatePick, StartPick, AddPickLine, RemovePickLine,
///     CompletePick, CancelPick; CreateStockTransfer, AddStockTransferLine,
///     RemoveStockTransferLine, DispatchStockTransfer, ReceiveStockTransfer,
///     CancelStockTransfer.
///   Queries (13): GetWarehouseById, ListWarehouses;
///     GetStorageLocationById, ListStorageLocations; GetPutawayById,
///     ListPutaways, ListPutawayLines; GetPickById, ListPicks,
///     ListPickLines; GetStockTransferById, ListStockTransfers,
///     ListStockTransferLines.
///   Consumers (0): Warehouse publishes only — it listens to no other
///     service's events. Putaways are created by warehouse staff for a
///     posted GRN (GrnId supplied by the caller), picks for a sales order.
///   Outbox events (5, Shared.Contracts): WarehouseCreated (aggregate
///     "Warehouse"), WarehousePutawayCompleted (aggregate "Putaway"),
///     WarehousePickCompleted (aggregate "Pick"),
///     WarehouseStockTransferDispatched / WarehouseStockTransferReceived
///     (aggregate "StockTransfer"). DRAFT creation of a putaway, pick or
///     transfer emits nothing; updates, deletes and cancellations emit
///     nothing either.
///   One in-memory-only caveat, documented where it bites: the fake unit
///     of work has no transaction, so a handler that mutates entities and
///     then fails leaves the mutations in memory. The one place that bites
///     is ReceiveStockTransfer: it records QtyReceived line by line, so a
///     later line's failure leaves earlier lines mutated. A test must NOT
///     assert line state after a failed multi-line receive — it asserts the
///     failure result and the outbox instead. (Single-line failures are
///     safe: RecordReceived validates before assigning.)
/// </summary>
public sealed class HandlerTests
{
    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.UtcNow);

    // ------------------------------------------------------------------
    // Warehouses.
    // ------------------------------------------------------------------

    [Fact]
    public async Task CreateWarehouse_Succeeds_EmitsWarehouseCreated_WithRealId()
    {
        var world = new World();

        var result = await world.CreateWarehouseHandler().Handle(
            new CreateWarehouseCommand(new CreateWarehouseRequest("WH-001", "Main", null, null)),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Code.Should().Be("WH-001");
        result.Value.Name.Should().Be("Main");
        world.Outbox.Written.Should().ContainSingle();
        var (aggregateType, aggregateId, eventType, payload) = world.Outbox.Written[0];
        aggregateType.Should().Be("Warehouse");
        aggregateId.Should().Be(result.Value.Id);
        aggregateId.Should().NotBe(Guid.Empty);
        eventType.Should().Be(nameof(WarehouseCreated));
        var evt = (WarehouseCreated)payload;
        evt.WarehouseId.Should().Be(result.Value.Id);
        evt.Code.Should().Be("WH-001");
        evt.Name.Should().Be("Main");
        world.Uow.SaveChangesCalls.Should().Be(1);
    }

    [Fact]
    public async Task CreateWarehouse_DuplicateCode_ReturnsConflict()
    {
        var world = new World();
        world.SeedWarehouse("WH-001");

        var duplicate = await world.CreateWarehouseHandler().Handle(
            new CreateWarehouseCommand(new CreateWarehouseRequest("WH-001", "Other", null, null)),
            CancellationToken.None);

        duplicate.IsFailure.Should().BeTrue();
        duplicate.Error!.Code.Should().Be("conflict");
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task UpdateWarehouse_Succeeds_UnknownReturnsNotFound()
    {
        var world = new World();
        var warehouse = world.SeedWarehouse("WH-001");

        var result = await world.UpdateWarehouseHandler().Handle(
            new UpdateWarehouseCommand(warehouse.Id,
                new UpdateWarehouseRequest("Renamed", Guid.NewGuid(), "2 Other Road")),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Name.Should().Be("Renamed");
        result.Value.Code.Should().Be("WH-001");

        var unknown = await world.UpdateWarehouseHandler().Handle(
            new UpdateWarehouseCommand(Guid.NewGuid(),
                new UpdateWarehouseRequest("Renamed", null, null)),
            CancellationToken.None);
        unknown.IsFailure.Should().BeTrue();
        unknown.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task UpdateWarehouse_EmptyName_ReturnsValidation()
    {
        var world = new World();
        var warehouse = world.SeedWarehouse("WH-001");

        var result = await world.UpdateWarehouseHandler().Handle(
            new UpdateWarehouseCommand(warehouse.Id,
                new UpdateWarehouseRequest("", null, null)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task DeleteWarehouse_Succeeds_NoReferences()
    {
        var world = new World();
        var warehouse = world.SeedWarehouse("WH-001");

        var result = await world.DeleteWarehouseHandler().Handle(
            new DeleteWarehouseCommand(warehouse.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        world.Warehouses.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task DeleteWarehouse_Unknown_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.DeleteWarehouseHandler().Handle(
            new DeleteWarehouseCommand(Guid.NewGuid()), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task DeleteWarehouse_WithReferences_ReturnsConflict()
    {
        // Referenced by a storage location.
        var byLocation = new World();
        var warehouseA = byLocation.SeedWarehouse("WH-A");
        byLocation.SeedLocation(warehouseA.Id, "A-01");
        (await byLocation.DeleteWarehouseHandler().Handle(
            new DeleteWarehouseCommand(warehouseA.Id), CancellationToken.None))
            .Error!.Code.Should().Be("conflict");

        // Referenced by a putaway.
        var byPutaway = new World();
        var warehouseB = byPutaway.SeedWarehouse("WH-B");
        byPutaway.SeedPutaway(warehouseB.Id);
        (await byPutaway.DeleteWarehouseHandler().Handle(
            new DeleteWarehouseCommand(warehouseB.Id), CancellationToken.None))
            .Error!.Code.Should().Be("conflict");

        // Referenced by a pick.
        var byPick = new World();
        var warehouseC = byPick.SeedWarehouse("WH-C");
        byPick.SeedPick(warehouseC.Id);
        (await byPick.DeleteWarehouseHandler().Handle(
            new DeleteWarehouseCommand(warehouseC.Id), CancellationToken.None))
            .Error!.Code.Should().Be("conflict");
    }

    // ------------------------------------------------------------------
    // Storage locations.
    // ------------------------------------------------------------------

    [Fact]
    public async Task CreateStorageLocation_Succeeds_NoOutboxEvent()
    {
        var world = new World();
        var warehouse = world.SeedWarehouse("WH-001");

        var result = await world.CreateStorageLocationHandler().Handle(
            new CreateStorageLocationCommand(
                new CreateStorageLocationRequest(warehouse.Id, "A-01", "Zone A", 100m)),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Code.Should().Be("A-01");
        result.Value.WarehouseId.Should().Be(warehouse.Id);
        world.Outbox.Written.Should().BeEmpty();
        world.Uow.SaveChangesCalls.Should().Be(1);
    }

    [Fact]
    public async Task CreateStorageLocation_UnknownWarehouse_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.CreateStorageLocationHandler().Handle(
            new CreateStorageLocationCommand(
                new CreateStorageLocationRequest(Guid.NewGuid(), "A-01", null, null)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task CreateStorageLocation_DuplicateCodeSameWarehouse_ReturnsConflict_DifferentWarehouse_Succeeds()
    {
        var world = new World();
        var warehouseA = world.SeedWarehouse("WH-A");
        var warehouseB = world.SeedWarehouse("WH-B");
        world.SeedLocation(warehouseA.Id, "A-01");

        var duplicate = await world.CreateStorageLocationHandler().Handle(
            new CreateStorageLocationCommand(
                new CreateStorageLocationRequest(warehouseA.Id, "A-01", null, null)),
            CancellationToken.None);
        duplicate.IsFailure.Should().BeTrue();
        duplicate.Error!.Code.Should().Be("conflict");

        var otherWarehouse = await world.CreateStorageLocationHandler().Handle(
            new CreateStorageLocationCommand(
                new CreateStorageLocationRequest(warehouseB.Id, "A-01", null, null)),
            CancellationToken.None);
        otherWarehouse.IsSuccess.Should().BeTrue();
    }

    [Fact]
    public async Task UpdateStorageLocation_Succeeds_UnknownReturnsNotFound()
    {
        var world = new World();
        var warehouse = world.SeedWarehouse("WH-001");
        var location = world.SeedLocation(warehouse.Id, "A-01");

        var result = await world.UpdateStorageLocationHandler().Handle(
            new UpdateStorageLocationCommand(location.Id,
                new UpdateStorageLocationRequest("Zone B", 50m)),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Zone.Should().Be("Zone B");
        result.Value.Capacity.Should().Be(50m);
        result.Value.Code.Should().Be("A-01");

        var unknown = await world.UpdateStorageLocationHandler().Handle(
            new UpdateStorageLocationCommand(Guid.NewGuid(),
                new UpdateStorageLocationRequest(null, null)),
            CancellationToken.None);
        unknown.IsFailure.Should().BeTrue();
        unknown.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task DeleteStorageLocation_Succeeds_NoReferences()
    {
        var world = new World();
        var warehouse = world.SeedWarehouse("WH-001");
        var location = world.SeedLocation(warehouse.Id, "A-01");

        var result = await world.DeleteStorageLocationHandler().Handle(
            new DeleteStorageLocationCommand(location.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        world.Locations.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task DeleteStorageLocation_Unknown_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.DeleteStorageLocationHandler().Handle(
            new DeleteStorageLocationCommand(Guid.NewGuid()), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task DeleteStorageLocation_WithLines_ReturnsConflict()
    {
        // Referenced by a putaway line.
        var byPutaway = new World();
        var warehouseA = byPutaway.SeedWarehouse("WH-A");
        var locationA = byPutaway.SeedLocation(warehouseA.Id, "A-01");
        var putaway = byPutaway.SeedPutaway(warehouseA.Id);
        byPutaway.SeedPutawayLine(putaway.Id, locationA.Id, 5m);
        (await byPutaway.DeleteStorageLocationHandler().Handle(
            new DeleteStorageLocationCommand(locationA.Id), CancellationToken.None))
            .Error!.Code.Should().Be("conflict");

        // Referenced by a pick line.
        var byPick = new World();
        var warehouseB = byPick.SeedWarehouse("WH-B");
        var locationB = byPick.SeedLocation(warehouseB.Id, "B-01");
        var pick = byPick.SeedPick(warehouseB.Id);
        byPick.SeedPickLine(pick.Id, locationB.Id, 2m);
        (await byPick.DeleteStorageLocationHandler().Handle(
            new DeleteStorageLocationCommand(locationB.Id), CancellationToken.None))
            .Error!.Code.Should().Be("conflict");
    }

    // ------------------------------------------------------------------
    // Putaways.
    // ------------------------------------------------------------------

    [Fact]
    public async Task CreatePutaway_Succeeds_NoOutboxEvent()
    {
        var world = new World();
        var warehouse = world.SeedWarehouse("WH-001");

        var result = await world.CreatePutawayHandler().Handle(
            new CreatePutawayCommand(
                new CreatePutawayRequest(Guid.NewGuid(), warehouse.Id, Today)),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(Putaway.Draft);
        result.Value.WarehouseId.Should().Be(warehouse.Id);
        world.Outbox.Written.Should().BeEmpty();
        world.Uow.SaveChangesCalls.Should().Be(1);
    }

    [Fact]
    public async Task CreatePutaway_UnknownWarehouse_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.CreatePutawayHandler().Handle(
            new CreatePutawayCommand(
                new CreatePutawayRequest(Guid.NewGuid(), Guid.NewGuid(), null)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task StartPutaway_Succeeds_StartAgain_ReturnsValidation()
    {
        var world = new World();
        var warehouse = world.SeedWarehouse("WH-001");
        var putaway = world.SeedPutaway(warehouse.Id);

        var started = await world.StartPutawayHandler().Handle(
            new StartPutawayCommand(putaway.Id), CancellationToken.None);
        started.IsSuccess.Should().BeTrue();
        started.Value!.Status.Should().Be(Putaway.InProgress);

        var again = await world.StartPutawayHandler().Handle(
            new StartPutawayCommand(putaway.Id), CancellationToken.None);
        again.IsFailure.Should().BeTrue();
        again.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task StartPutaway_Unknown_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.StartPutawayHandler().Handle(
            new StartPutawayCommand(Guid.NewGuid()), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task AddPutawayLine_Succeeds_InDraft_And_InProgress()
    {
        var world = new World();
        var warehouse = world.SeedWarehouse("WH-001");
        var location = world.SeedLocation(warehouse.Id, "A-01");
        var putaway = world.SeedPutaway(warehouse.Id);

        var inDraft = await world.AddPutawayLineHandler().Handle(
            new AddPutawayLineCommand(putaway.Id,
                new AddPutawayLineRequest(Guid.NewGuid(), location.Id, 5m)),
            CancellationToken.None);
        inDraft.IsSuccess.Should().BeTrue();
        inDraft.Value!.Qty.Should().Be(5m);

        await world.StartPutawayHandler().Handle(
            new StartPutawayCommand(putaway.Id), CancellationToken.None);

        var inProgress = await world.AddPutawayLineHandler().Handle(
            new AddPutawayLineCommand(putaway.Id,
                new AddPutawayLineRequest(Guid.NewGuid(), location.Id, 3m)),
            CancellationToken.None);
        inProgress.IsSuccess.Should().BeTrue();
        world.PutawayLines.Items.Should().HaveCount(2);
    }

    [Fact]
    public async Task AddPutawayLine_UnknownPutaway_NotFound_UnknownLocation_NotFound()
    {
        var world = new World();
        var warehouse = world.SeedWarehouse("WH-001");
        var location = world.SeedLocation(warehouse.Id, "A-01");
        var putaway = world.SeedPutaway(warehouse.Id);

        var unknownPutaway = await world.AddPutawayLineHandler().Handle(
            new AddPutawayLineCommand(Guid.NewGuid(),
                new AddPutawayLineRequest(Guid.NewGuid(), location.Id, 5m)),
            CancellationToken.None);
        unknownPutaway.IsFailure.Should().BeTrue();
        unknownPutaway.Error!.Code.Should().Be("not_found");

        var unknownLocation = await world.AddPutawayLineHandler().Handle(
            new AddPutawayLineCommand(putaway.Id,
                new AddPutawayLineRequest(Guid.NewGuid(), Guid.NewGuid(), 5m)),
            CancellationToken.None);
        unknownLocation.IsFailure.Should().BeTrue();
        unknownLocation.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task AddPutawayLine_WrongWarehouse_ReturnsValidation()
    {
        var world = new World();
        var warehouseA = world.SeedWarehouse("WH-A");
        var warehouseB = world.SeedWarehouse("WH-B");
        var locationB = world.SeedLocation(warehouseB.Id, "B-01");
        var putaway = world.SeedPutaway(warehouseA.Id);

        var result = await world.AddPutawayLineHandler().Handle(
            new AddPutawayLineCommand(putaway.Id,
                new AddPutawayLineRequest(Guid.NewGuid(), locationB.Id, 5m)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        world.PutawayLines.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task AddPutawayLine_ToCompleted_ReturnsValidation()
    {
        var world = new World();
        var warehouse = world.SeedWarehouse("WH-001");
        var location = world.SeedLocation(warehouse.Id, "A-01");
        var putaway = await world.SeedCompletedPutawayAsync(warehouse.Id, location.Id);

        var result = await world.AddPutawayLineHandler().Handle(
            new AddPutawayLineCommand(putaway.Id,
                new AddPutawayLineRequest(Guid.NewGuid(), location.Id, 1m)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task RemovePutawayLine_Succeeds_UnknownLine_NotFound_LineFromOtherPutaway_NotFound()
    {
        var world = new World();
        var warehouse = world.SeedWarehouse("WH-001");
        var location = world.SeedLocation(warehouse.Id, "A-01");
        var putaway = world.SeedPutaway(warehouse.Id);
        var line = world.SeedPutawayLine(putaway.Id, location.Id, 5m);

        var removed = await world.RemovePutawayLineHandler().Handle(
            new RemovePutawayLineCommand(putaway.Id, line.Id), CancellationToken.None);
        removed.IsSuccess.Should().BeTrue();
        world.PutawayLines.Items.Should().BeEmpty();

        var unknown = await world.RemovePutawayLineHandler().Handle(
            new RemovePutawayLineCommand(putaway.Id, Guid.NewGuid()), CancellationToken.None);
        unknown.IsFailure.Should().BeTrue();
        unknown.Error!.Code.Should().Be("not_found");

        var otherPutaway = world.SeedPutaway(warehouse.Id);
        var otherLine = world.SeedPutawayLine(otherPutaway.Id, location.Id, 1m);
        var wrongParent = await world.RemovePutawayLineHandler().Handle(
            new RemovePutawayLineCommand(putaway.Id, otherLine.Id), CancellationToken.None);
        wrongParent.IsFailure.Should().BeTrue();
        wrongParent.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task RemovePutawayLine_FromCompleted_ReturnsValidation()
    {
        var world = new World();
        var warehouse = world.SeedWarehouse("WH-001");
        var location = world.SeedLocation(warehouse.Id, "A-01");
        var putaway = await world.SeedCompletedPutawayAsync(warehouse.Id, location.Id);
        var lineId = world.PutawayLines.Items[0].Id;

        var result = await world.RemovePutawayLineHandler().Handle(
            new RemovePutawayLineCommand(putaway.Id, lineId), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        world.PutawayLines.Items.Should().HaveCount(1);
    }

    [Fact]
    public async Task CompletePutaway_NoLines_ReturnsValidation()
    {
        var world = new World();
        var warehouse = world.SeedWarehouse("WH-001");
        var putaway = world.SeedPutaway(warehouse.Id);
        await world.StartPutawayHandler().Handle(
            new StartPutawayCommand(putaway.Id), CancellationToken.None);

        var result = await world.CompletePutawayHandler().Handle(
            new CompletePutawayCommand(putaway.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task CompletePutaway_FromDraft_ReturnsValidation()
    {
        var world = new World();
        var warehouse = world.SeedWarehouse("WH-001");
        var location = world.SeedLocation(warehouse.Id, "A-01");
        var putaway = world.SeedPutaway(warehouse.Id);
        world.SeedPutawayLine(putaway.Id, location.Id, 5m);

        // Lines exist, but the putaway was never started.
        var result = await world.CompletePutawayHandler().Handle(
            new CompletePutawayCommand(putaway.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task CompletePutaway_Succeeds_EmitsEvent_WithRealIds()
    {
        var world = new World();
        var warehouse = world.SeedWarehouse("WH-001");
        var location = world.SeedLocation(warehouse.Id, "A-01");
        var putaway = world.SeedPutaway(warehouse.Id);
        world.SeedPutawayLine(putaway.Id, location.Id, 5m);
        await world.StartPutawayHandler().Handle(
            new StartPutawayCommand(putaway.Id), CancellationToken.None);

        var result = await world.CompletePutawayHandler().Handle(
            new CompletePutawayCommand(putaway.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(Putaway.Completed);
        world.Outbox.Written.Should().ContainSingle();
        var (aggregateType, aggregateId, eventType, payload) = world.Outbox.Written[0];
        aggregateType.Should().Be("Putaway");
        aggregateId.Should().Be(putaway.Id);
        eventType.Should().Be(nameof(WarehousePutawayCompleted));
        var evt = (WarehousePutawayCompleted)payload;
        evt.PutawayId.Should().Be(putaway.Id);
        evt.GrnId.Should().Be(putaway.GrnId);
        evt.WarehouseId.Should().Be(warehouse.Id);

        // Completing again is a wrong-state failure, not a second event.
        var again = await world.CompletePutawayHandler().Handle(
            new CompletePutawayCommand(putaway.Id), CancellationToken.None);
        again.IsFailure.Should().BeTrue();
        again.Error!.Code.Should().Be("validation");
        world.Outbox.Written.Should().ContainSingle();
    }

    // ------------------------------------------------------------------
    // Picks.
    // ------------------------------------------------------------------

    [Fact]
    public async Task CreatePick_Succeeds_NoOutboxEvent()
    {
        var world = new World();
        var warehouse = world.SeedWarehouse("WH-001");

        var result = await world.CreatePickHandler().Handle(
            new CreatePickCommand(new CreatePickRequest(Guid.NewGuid(), warehouse.Id, null)),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(Pick.Draft);
        world.Outbox.Written.Should().BeEmpty();
        world.Uow.SaveChangesCalls.Should().Be(1);
    }

    [Fact]
    public async Task CreatePick_UnknownWarehouse_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.CreatePickHandler().Handle(
            new CreatePickCommand(new CreatePickRequest(Guid.NewGuid(), Guid.NewGuid(), null)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task StartPick_Succeeds_StartAgain_ReturnsValidation()
    {
        var world = new World();
        var warehouse = world.SeedWarehouse("WH-001");
        var pick = world.SeedPick(warehouse.Id);

        var started = await world.StartPickHandler().Handle(
            new StartPickCommand(pick.Id), CancellationToken.None);
        started.IsSuccess.Should().BeTrue();
        started.Value!.Status.Should().Be(Pick.InProgress);

        var again = await world.StartPickHandler().Handle(
            new StartPickCommand(pick.Id), CancellationToken.None);
        again.IsFailure.Should().BeTrue();
        again.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task AddPickLine_Succeeds()
    {
        var world = new World();
        var warehouse = world.SeedWarehouse("WH-001");
        var location = world.SeedLocation(warehouse.Id, "A-01");
        var pick = world.SeedPick(warehouse.Id);

        var result = await world.AddPickLineHandler().Handle(
            new AddPickLineCommand(pick.Id,
                new AddPickLineRequest(Guid.NewGuid(), location.Id, 2m)),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.QtyPicked.Should().Be(2m);
    }

    [Fact]
    public async Task AddPickLine_WrongWarehouse_ReturnsValidation()
    {
        var world = new World();
        var warehouseA = world.SeedWarehouse("WH-A");
        var warehouseB = world.SeedWarehouse("WH-B");
        var locationB = world.SeedLocation(warehouseB.Id, "B-01");
        var pick = world.SeedPick(warehouseA.Id);

        var result = await world.AddPickLineHandler().Handle(
            new AddPickLineCommand(pick.Id,
                new AddPickLineRequest(Guid.NewGuid(), locationB.Id, 2m)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        world.PickLines.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task AddPickLine_ToCompleted_And_Cancelled_ReturnsValidation()
    {
        var world = new World();
        var warehouse = world.SeedWarehouse("WH-001");
        var location = world.SeedLocation(warehouse.Id, "A-01");

        var completed = await world.SeedCompletedPickAsync(warehouse.Id, location.Id);
        var toCompleted = await world.AddPickLineHandler().Handle(
            new AddPickLineCommand(completed.Id,
                new AddPickLineRequest(Guid.NewGuid(), location.Id, 1m)),
            CancellationToken.None);
        toCompleted.IsFailure.Should().BeTrue();
        toCompleted.Error!.Code.Should().Be("validation");

        var pick = world.SeedPick(warehouse.Id);
        await world.CancelPickHandler().Handle(
            new CancelPickCommand(pick.Id), CancellationToken.None);
        var toCancelled = await world.AddPickLineHandler().Handle(
            new AddPickLineCommand(pick.Id,
                new AddPickLineRequest(Guid.NewGuid(), location.Id, 1m)),
            CancellationToken.None);
        toCancelled.IsFailure.Should().BeTrue();
        toCancelled.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task RemovePickLine_Succeeds_UnknownLine_NotFound()
    {
        var world = new World();
        var warehouse = world.SeedWarehouse("WH-001");
        var location = world.SeedLocation(warehouse.Id, "A-01");
        var pick = world.SeedPick(warehouse.Id);
        var line = world.SeedPickLine(pick.Id, location.Id, 2m);

        var removed = await world.RemovePickLineHandler().Handle(
            new RemovePickLineCommand(pick.Id, line.Id), CancellationToken.None);
        removed.IsSuccess.Should().BeTrue();
        world.PickLines.Items.Should().BeEmpty();

        var unknown = await world.RemovePickLineHandler().Handle(
            new RemovePickLineCommand(pick.Id, Guid.NewGuid()), CancellationToken.None);
        unknown.IsFailure.Should().BeTrue();
        unknown.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task RemovePickLine_FromCompleted_ReturnsValidation()
    {
        var world = new World();
        var warehouse = world.SeedWarehouse("WH-001");
        var location = world.SeedLocation(warehouse.Id, "A-01");
        var pick = await world.SeedCompletedPickAsync(warehouse.Id, location.Id);
        var lineId = world.PickLines.Items[0].Id;

        var result = await world.RemovePickLineHandler().Handle(
            new RemovePickLineCommand(pick.Id, lineId), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        world.PickLines.Items.Should().HaveCount(1);
    }

    [Fact]
    public async Task CompletePick_NoLines_ReturnsValidation()
    {
        var world = new World();
        var warehouse = world.SeedWarehouse("WH-001");
        var pick = world.SeedPick(warehouse.Id);
        await world.StartPickHandler().Handle(
            new StartPickCommand(pick.Id), CancellationToken.None);

        var result = await world.CompletePickHandler().Handle(
            new CompletePickCommand(pick.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task CompletePick_Succeeds_EmitsEvent_WithRealIds()
    {
        var world = new World();
        var warehouse = world.SeedWarehouse("WH-001");
        var location = world.SeedLocation(warehouse.Id, "A-01");
        var pick = world.SeedPick(warehouse.Id);
        world.SeedPickLine(pick.Id, location.Id, 2m);
        await world.StartPickHandler().Handle(
            new StartPickCommand(pick.Id), CancellationToken.None);

        var result = await world.CompletePickHandler().Handle(
            new CompletePickCommand(pick.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(Pick.Completed);
        world.Outbox.Written.Should().ContainSingle();
        var (aggregateType, aggregateId, eventType, payload) = world.Outbox.Written[0];
        aggregateType.Should().Be("Pick");
        aggregateId.Should().Be(pick.Id);
        eventType.Should().Be(nameof(WarehousePickCompleted));
        var evt = (WarehousePickCompleted)payload;
        evt.PickId.Should().Be(pick.Id);
        evt.OrderId.Should().Be(pick.OrderId);
        evt.WarehouseId.Should().Be(warehouse.Id);
    }

    [Fact]
    public async Task CancelPick_FromDraft_Succeeds_FromInProgress_Succeeds_FromCompleted_ReturnsValidation()
    {
        var world = new World();
        var warehouse = world.SeedWarehouse("WH-001");

        var fromDraft = world.SeedPick(warehouse.Id);
        var cancelledDraft = await world.CancelPickHandler().Handle(
            new CancelPickCommand(fromDraft.Id), CancellationToken.None);
        cancelledDraft.IsSuccess.Should().BeTrue();
        cancelledDraft.Value!.Status.Should().Be(Pick.Cancelled);

        var fromProgress = world.SeedPick(warehouse.Id);
        await world.StartPickHandler().Handle(
            new StartPickCommand(fromProgress.Id), CancellationToken.None);
        var cancelledProgress = await world.CancelPickHandler().Handle(
            new CancelPickCommand(fromProgress.Id), CancellationToken.None);
        cancelledProgress.IsSuccess.Should().BeTrue();
        cancelledProgress.Value!.Status.Should().Be(Pick.Cancelled);

        var location = world.SeedLocation(warehouse.Id, "A-01");
        var completed = await world.SeedCompletedPickAsync(warehouse.Id, location.Id);
        var cancelledCompleted = await world.CancelPickHandler().Handle(
            new CancelPickCommand(completed.Id), CancellationToken.None);
        cancelledCompleted.IsFailure.Should().BeTrue();
        cancelledCompleted.Error!.Code.Should().Be("validation");
        world.Outbox.Written.Should().ContainSingle(); // only the pick completion
    }

    [Fact]
    public async Task CancelPick_Unknown_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.CancelPickHandler().Handle(
            new CancelPickCommand(Guid.NewGuid()), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    // ------------------------------------------------------------------
    // Stock transfers.
    // ------------------------------------------------------------------

    [Fact]
    public async Task CreateStockTransfer_Succeeds_NoOutboxEvent()
    {
        var world = new World();

        var result = await world.CreateStockTransferHandler().Handle(
            new CreateStockTransferCommand(new CreateStockTransferRequest(
                "TRF-1001", Guid.NewGuid(), Guid.NewGuid(), null)),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(StockTransfer.Draft);
        result.Value.TransferNumber.Should().Be("TRF-1001");
        world.Outbox.Written.Should().BeEmpty();
        world.Uow.SaveChangesCalls.Should().Be(1);
    }

    [Fact]
    public async Task CreateStockTransfer_DuplicateNumber_ReturnsConflict()
    {
        var world = new World();
        world.SeedTransfer("TRF-1001");

        var duplicate = await world.CreateStockTransferHandler().Handle(
            new CreateStockTransferCommand(new CreateStockTransferRequest(
                "TRF-1001", Guid.NewGuid(), Guid.NewGuid(), null)),
            CancellationToken.None);

        duplicate.IsFailure.Should().BeTrue();
        duplicate.Error!.Code.Should().Be("conflict");
    }

    [Fact]
    public async Task CreateStockTransfer_IdempotencyReplay_ReturnsOriginal_NoSecondRow()
    {
        var world = new World();

        var first = await world.CreateStockTransferHandler().Handle(
            new CreateStockTransferCommand(new CreateStockTransferRequest(
                "TRF-1001", Guid.NewGuid(), Guid.NewGuid(), "key-1")),
            CancellationToken.None);
        first.IsSuccess.Should().BeTrue();

        // Same key, different number: the original comes back, no second row.
        var replay = await world.CreateStockTransferHandler().Handle(
            new CreateStockTransferCommand(new CreateStockTransferRequest(
                "TRF-1002", Guid.NewGuid(), Guid.NewGuid(), "key-1")),
            CancellationToken.None);

        replay.IsSuccess.Should().BeTrue();
        replay.Value!.Id.Should().Be(first.Value!.Id);
        replay.Value.TransferNumber.Should().Be("TRF-1001");
        world.Transfers.Items.Should().ContainSingle();
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task CreateStockTransfer_SameStore_ReturnsValidation()
    {
        var world = new World();
        var storeId = Guid.NewGuid();

        var result = await world.CreateStockTransferHandler().Handle(
            new CreateStockTransferCommand(new CreateStockTransferRequest(
                "TRF-1001", storeId, storeId, null)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        world.Transfers.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task AddStockTransferLine_Succeeds_OnlyDraft()
    {
        var world = new World();
        var transfer = world.SeedTransfer("TRF-1001");

        var added = await world.AddStockTransferLineHandler().Handle(
            new AddStockTransferLineCommand(transfer.Id,
                new AddStockTransferLineRequest(Guid.NewGuid(), 5m)),
            CancellationToken.None);
        added.IsSuccess.Should().BeTrue();
        added.Value!.Qty.Should().Be(5m);
        added.Value.QtyReceived.Should().Be(0m);

        await world.DispatchStockTransferHandler().Handle(
            new DispatchStockTransferCommand(transfer.Id), CancellationToken.None);

        var afterDispatch = await world.AddStockTransferLineHandler().Handle(
            new AddStockTransferLineCommand(transfer.Id,
                new AddStockTransferLineRequest(Guid.NewGuid(), 1m)),
            CancellationToken.None);
        afterDispatch.IsFailure.Should().BeTrue();
        afterDispatch.Error!.Code.Should().Be("validation");
        world.TransferLines.Items.Should().ContainSingle();
    }

    [Fact]
    public async Task RemoveStockTransferLine_Succeeds_OnlyDraft()
    {
        var world = new World();
        var transfer = world.SeedTransfer("TRF-1001");
        var line = world.SeedTransferLine(transfer.Id, 5m);

        var removed = await world.RemoveStockTransferLineHandler().Handle(
            new RemoveStockTransferLineCommand(transfer.Id, line.Id), CancellationToken.None);
        removed.IsSuccess.Should().BeTrue();
        world.TransferLines.Items.Should().BeEmpty();

        var unknown = await world.RemoveStockTransferLineHandler().Handle(
            new RemoveStockTransferLineCommand(transfer.Id, Guid.NewGuid()), CancellationToken.None);
        unknown.IsFailure.Should().BeTrue();
        unknown.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task DispatchStockTransfer_NoLines_ReturnsValidation()
    {
        var world = new World();
        var transfer = world.SeedTransfer("TRF-1001");

        var result = await world.DispatchStockTransferHandler().Handle(
            new DispatchStockTransferCommand(transfer.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task DispatchStockTransfer_Succeeds_EmitsEvent_WithRealIds()
    {
        var world = new World();
        var transfer = world.SeedTransfer("TRF-1001");
        var line = world.SeedTransferLine(transfer.Id, 5m);
        var secondLine = world.SeedTransferLine(transfer.Id, 3m);

        var result = await world.DispatchStockTransferHandler().Handle(
            new DispatchStockTransferCommand(transfer.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(StockTransfer.InTransit);
        world.Outbox.Written.Should().ContainSingle();
        var (aggregateType, aggregateId, eventType, payload) = world.Outbox.Written[0];
        aggregateType.Should().Be("StockTransfer");
        aggregateId.Should().Be(transfer.Id);
        eventType.Should().Be(nameof(WarehouseStockTransferDispatched));
        var evt = (WarehouseStockTransferDispatched)payload;
        evt.TransferId.Should().Be(transfer.Id);
        evt.TransferNumber.Should().Be("TRF-1001");
        evt.FromStoreId.Should().Be(transfer.FromStoreId);
        evt.ToStoreId.Should().Be(transfer.ToStoreId);
        // L12: the event carries every sent line for Inventory's stock-out.
        evt.Lines.Should().HaveCount(2);
        evt.Lines.Should().Contain(l => l.SkuId == line.SkuId && l.Qty == 5m);
        evt.Lines.Should().Contain(l => l.SkuId == secondLine.SkuId && l.Qty == 3m);
    }

    [Fact]
    public async Task DispatchStockTransfer_Again_ReturnsValidation()
    {
        var world = new World();
        var transfer = world.SeedTransfer("TRF-1001");
        world.SeedTransferLine(transfer.Id, 5m);
        await world.DispatchStockTransferHandler().Handle(
            new DispatchStockTransferCommand(transfer.Id), CancellationToken.None);

        var again = await world.DispatchStockTransferHandler().Handle(
            new DispatchStockTransferCommand(transfer.Id), CancellationToken.None);

        again.IsFailure.Should().BeTrue();
        again.Error!.Code.Should().Be("validation");
        world.Outbox.Written.Should().ContainSingle();
    }

    [Fact]
    public async Task ReceiveStockTransfer_ShortReceipt_Succeeds_RecordsQtyReceived_EmitsEvent()
    {
        var world = new World();
        var transfer = world.SeedTransfer("TRF-1001");
        var lineA = world.SeedTransferLine(transfer.Id, 5m);
        var lineB = world.SeedTransferLine(transfer.Id, 3m);
        await world.DispatchStockTransferHandler().Handle(
            new DispatchStockTransferCommand(transfer.Id), CancellationToken.None);
        world.Outbox.Written.Clear();

        var result = await world.ReceiveStockTransferHandler().Handle(
            new ReceiveStockTransferCommand(transfer.Id, new ReceiveStockTransferRequest(
                new[]
                {
                    new ReceiveStockTransferLineRequest(lineA.Id, 4m),
                    new ReceiveStockTransferLineRequest(lineB.Id, 3m),
                })),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(StockTransfer.Received);
        world.TransferLines.Items.First(l => l.Id == lineA.Id).QtyReceived.Should().Be(4m);
        world.TransferLines.Items.First(l => l.Id == lineB.Id).QtyReceived.Should().Be(3m);
        world.Outbox.Written.Should().ContainSingle();
        var (aggregateType, aggregateId, eventType, payload) = world.Outbox.Written[0];
        aggregateType.Should().Be("StockTransfer");
        aggregateId.Should().Be(transfer.Id);
        eventType.Should().Be(nameof(WarehouseStockTransferReceived));
        var evt = (WarehouseStockTransferReceived)payload;
        evt.TransferId.Should().Be(transfer.Id);
        evt.TransferNumber.Should().Be("TRF-1001");
        // L13: the event carries the received quantities (short receipt
        // visible: 4 of 5), so Inventory posts in only what arrived.
        evt.Lines.Should().HaveCount(2);
        evt.Lines.Should().Contain(l => l.SkuId == lineA.SkuId && l.QtyReceived == 4m);
        evt.Lines.Should().Contain(l => l.SkuId == lineB.SkuId && l.QtyReceived == 3m);
    }

    [Fact]
    public async Task ReceiveStockTransfer_FromDraft_ReturnsValidation()
    {
        var world = new World();
        var transfer = world.SeedTransfer("TRF-1001");
        var line = world.SeedTransferLine(transfer.Id, 5m);

        var result = await world.ReceiveStockTransferHandler().Handle(
            new ReceiveStockTransferCommand(transfer.Id, new ReceiveStockTransferRequest(
                new[] { new ReceiveStockTransferLineRequest(line.Id, 5m) })),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task ReceiveStockTransfer_OverReceipt_ReturnsValidation()
    {
        var world = new World();
        var transfer = world.SeedTransfer("TRF-1001");
        var line = world.SeedTransferLine(transfer.Id, 5m);
        await world.DispatchStockTransferHandler().Handle(
            new DispatchStockTransferCommand(transfer.Id), CancellationToken.None);

        var result = await world.ReceiveStockTransferHandler().Handle(
            new ReceiveStockTransferCommand(transfer.Id, new ReceiveStockTransferRequest(
                new[] { new ReceiveStockTransferLineRequest(line.Id, 6m) })),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        // RecordReceived validates before assigning, so the line is untouched.
        world.TransferLines.Items.Should().ContainSingle();
        world.TransferLines.Items[0].QtyReceived.Should().Be(0m);
        world.Outbox.Written.Should().ContainSingle(); // dispatch only
    }

    [Fact]
    public async Task ReceiveStockTransfer_MissingLine_ReturnsValidation()
    {
        var world = new World();
        var transfer = world.SeedTransfer("TRF-1001");
        var lineA = world.SeedTransferLine(transfer.Id, 5m);
        world.SeedTransferLine(transfer.Id, 3m);
        await world.DispatchStockTransferHandler().Handle(
            new DispatchStockTransferCommand(transfer.Id), CancellationToken.None);

        // The receipt covers only one of the two lines.
        var result = await world.ReceiveStockTransferHandler().Handle(
            new ReceiveStockTransferCommand(transfer.Id, new ReceiveStockTransferRequest(
                new[] { new ReceiveStockTransferLineRequest(lineA.Id, 5m) })),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task ReceiveStockTransfer_LineFromOtherTransfer_ReturnsNotFound()
    {
        var world = new World();
        var transferA = world.SeedTransfer("TRF-A");
        var lineA = world.SeedTransferLine(transferA.Id, 5m);
        var transferB = world.SeedTransfer("TRF-B");
        var lineB = world.SeedTransferLine(transferB.Id, 2m);
        await world.DispatchStockTransferHandler().Handle(
            new DispatchStockTransferCommand(transferA.Id), CancellationToken.None);

        var result = await world.ReceiveStockTransferHandler().Handle(
            new ReceiveStockTransferCommand(transferA.Id, new ReceiveStockTransferRequest(
                new[]
                {
                    new ReceiveStockTransferLineRequest(lineA.Id, 5m),
                    new ReceiveStockTransferLineRequest(lineB.Id, 2m),
                })),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task ReceiveStockTransfer_DuplicateLineInRequest_ReturnsValidation()
    {
        var world = new World();
        var transfer = world.SeedTransfer("TRF-1001");
        var line = world.SeedTransferLine(transfer.Id, 5m);
        await world.DispatchStockTransferHandler().Handle(
            new DispatchStockTransferCommand(transfer.Id), CancellationToken.None);

        var result = await world.ReceiveStockTransferHandler().Handle(
            new ReceiveStockTransferCommand(transfer.Id, new ReceiveStockTransferRequest(
                new[]
                {
                    new ReceiveStockTransferLineRequest(line.Id, 3m),
                    new ReceiveStockTransferLineRequest(line.Id, 2m),
                })),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task CancelStockTransfer_FromDraft_Succeeds_FromInTransit_ReturnsValidation()
    {
        var world = new World();

        var fromDraft = world.SeedTransfer("TRF-1");
        var cancelled = await world.CancelStockTransferHandler().Handle(
            new CancelStockTransferCommand(fromDraft.Id), CancellationToken.None);
        cancelled.IsSuccess.Should().BeTrue();
        cancelled.Value!.Status.Should().Be(StockTransfer.Cancelled);

        var inTransit = world.SeedTransfer("TRF-2");
        world.SeedTransferLine(inTransit.Id, 5m);
        await world.DispatchStockTransferHandler().Handle(
            new DispatchStockTransferCommand(inTransit.Id), CancellationToken.None);
        var cancelInTransit = await world.CancelStockTransferHandler().Handle(
            new CancelStockTransferCommand(inTransit.Id), CancellationToken.None);
        cancelInTransit.IsFailure.Should().BeTrue();
        cancelInTransit.Error!.Code.Should().Be("validation");
        world.Outbox.Written.Should().ContainSingle(); // dispatch only
    }

    [Fact]
    public async Task CancelStockTransfer_Unknown_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.CancelStockTransferHandler().Handle(
            new CancelStockTransferCommand(Guid.NewGuid()), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    // ------------------------------------------------------------------
    // Queries.
    // ------------------------------------------------------------------

    [Fact]
    public async Task GetWarehouseById_Succeeds_NotFound()
    {
        var world = new World();
        var warehouse = world.SeedWarehouse("WH-001");

        var found = await world.GetWarehouseByIdHandler().Handle(
            new GetWarehouseByIdQuery(warehouse.Id), CancellationToken.None);
        found.IsSuccess.Should().BeTrue();
        found.Value!.Code.Should().Be("WH-001");

        var missing = await world.GetWarehouseByIdHandler().Handle(
            new GetWarehouseByIdQuery(Guid.NewGuid()), CancellationToken.None);
        missing.IsFailure.Should().BeTrue();
        missing.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task ListWarehouses_FiltersByStoreId_AndPages()
    {
        var world = new World();
        var storeA = Guid.NewGuid();
        var storeB = Guid.NewGuid();
        world.SeedWarehouse("WH-A1", storeA);
        world.SeedWarehouse("WH-A2", storeA);
        world.SeedWarehouse("WH-B1", storeB);

        var all = await world.ListWarehousesHandler().Handle(
            new ListWarehousesQuery(new PaginationParams(1, 20), null), CancellationToken.None);
        all.IsSuccess.Should().BeTrue();
        all.Value!.Total.Should().Be(3);

        var byStore = await world.ListWarehousesHandler().Handle(
            new ListWarehousesQuery(new PaginationParams(1, 20), storeA), CancellationToken.None);
        byStore.Value!.Total.Should().Be(2);
        byStore.Value.Items.Should().OnlyContain(w => w.StoreId == storeA);

        var page1 = await world.ListWarehousesHandler().Handle(
            new ListWarehousesQuery(new PaginationParams(1, 2), null), CancellationToken.None);
        page1.Value!.Items.Should().HaveCount(2);
        page1.Value.Total.Should().Be(3);
        var page2 = await world.ListWarehousesHandler().Handle(
            new ListWarehousesQuery(new PaginationParams(2, 2), null), CancellationToken.None);
        page2.Value!.Items.Should().HaveCount(1);
    }

    [Fact]
    public async Task GetStorageLocationById_Succeeds_NotFound()
    {
        var world = new World();
        var warehouse = world.SeedWarehouse("WH-001");
        var location = world.SeedLocation(warehouse.Id, "A-01");

        var found = await world.GetStorageLocationByIdHandler().Handle(
            new GetStorageLocationByIdQuery(location.Id), CancellationToken.None);
        found.IsSuccess.Should().BeTrue();
        found.Value!.Code.Should().Be("A-01");

        var missing = await world.GetStorageLocationByIdHandler().Handle(
            new GetStorageLocationByIdQuery(Guid.NewGuid()), CancellationToken.None);
        missing.IsFailure.Should().BeTrue();
        missing.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task ListStorageLocations_FiltersByWarehouseAndZone()
    {
        var world = new World();
        var warehouseA = world.SeedWarehouse("WH-A");
        var warehouseB = world.SeedWarehouse("WH-B");
        world.SeedLocation(warehouseA.Id, "A-01", "Zone A");
        world.SeedLocation(warehouseA.Id, "A-02", "Zone B");
        world.SeedLocation(warehouseB.Id, "B-01", "Zone A");

        var byWarehouse = await world.ListStorageLocationsHandler().Handle(
            new ListStorageLocationsQuery(new PaginationParams(1, 20), warehouseA.Id, null),
            CancellationToken.None);
        byWarehouse.Value!.Total.Should().Be(2);

        var byZone = await world.ListStorageLocationsHandler().Handle(
            new ListStorageLocationsQuery(new PaginationParams(1, 20), null, "Zone A"),
            CancellationToken.None);
        byZone.Value!.Total.Should().Be(2);

        var both = await world.ListStorageLocationsHandler().Handle(
            new ListStorageLocationsQuery(new PaginationParams(1, 20), warehouseA.Id, "Zone B"),
            CancellationToken.None);
        both.Value!.Total.Should().Be(1);
        both.Value.Items[0].Code.Should().Be("A-02");
    }

    [Fact]
    public async Task GetPutawayById_Succeeds_NotFound()
    {
        var world = new World();
        var warehouse = world.SeedWarehouse("WH-001");
        var putaway = world.SeedPutaway(warehouse.Id);

        var found = await world.GetPutawayByIdHandler().Handle(
            new GetPutawayByIdQuery(putaway.Id), CancellationToken.None);
        found.IsSuccess.Should().BeTrue();
        found.Value!.WarehouseId.Should().Be(warehouse.Id);

        var missing = await world.GetPutawayByIdHandler().Handle(
            new GetPutawayByIdQuery(Guid.NewGuid()), CancellationToken.None);
        missing.IsFailure.Should().BeTrue();
        missing.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task ListPutaways_FiltersByWarehouseStatusGrn()
    {
        var world = new World();
        var warehouseA = world.SeedWarehouse("WH-A");
        var warehouseB = world.SeedWarehouse("WH-B");
        var grn = Guid.NewGuid();
        var draft = world.SeedPutaway(warehouseA.Id, grn);
        world.SeedPutaway(warehouseA.Id, Guid.NewGuid());
        var inProgress = world.SeedPutaway(warehouseB.Id, grn);
        inProgress.Start();

        var byWarehouse = await world.ListPutawaysHandler().Handle(
            new ListPutawaysQuery(new PaginationParams(1, 20), warehouseA.Id, null, null),
            CancellationToken.None);
        byWarehouse.Value!.Total.Should().Be(2);

        var byStatus = await world.ListPutawaysHandler().Handle(
            new ListPutawaysQuery(new PaginationParams(1, 20), null, Putaway.InProgress, null),
            CancellationToken.None);
        byStatus.Value!.Total.Should().Be(1);
        byStatus.Value.Items[0].Id.Should().Be(inProgress.Id);

        var byGrn = await world.ListPutawaysHandler().Handle(
            new ListPutawaysQuery(new PaginationParams(1, 20), null, null, grn),
            CancellationToken.None);
        byGrn.Value!.Total.Should().Be(2);
        byGrn.Value.Items.Should().Contain(p => p.Id == draft.Id);
    }

    [Fact]
    public async Task ListPutawayLines_ReturnsOnlyThatPutawaysLines()
    {
        var world = new World();
        var warehouse = world.SeedWarehouse("WH-001");
        var location = world.SeedLocation(warehouse.Id, "A-01");
        var putawayA = world.SeedPutaway(warehouse.Id);
        var putawayB = world.SeedPutaway(warehouse.Id);
        world.SeedPutawayLine(putawayA.Id, location.Id, 5m);
        world.SeedPutawayLine(putawayA.Id, location.Id, 3m);
        world.SeedPutawayLine(putawayB.Id, location.Id, 1m);

        var lines = await world.ListPutawayLinesHandler().Handle(
            new ListPutawayLinesQuery(new PaginationParams(1, 20), putawayA.Id),
            CancellationToken.None);

        lines.IsSuccess.Should().BeTrue();
        lines.Value!.Total.Should().Be(2);
        lines.Value.Items.Should().OnlyContain(l => l.PutawayId == putawayA.Id);
    }

    [Fact]
    public async Task GetPickById_Succeeds_NotFound()
    {
        var world = new World();
        var warehouse = world.SeedWarehouse("WH-001");
        var pick = world.SeedPick(warehouse.Id);

        var found = await world.GetPickByIdHandler().Handle(
            new GetPickByIdQuery(pick.Id), CancellationToken.None);
        found.IsSuccess.Should().BeTrue();
        found.Value!.WarehouseId.Should().Be(warehouse.Id);

        var missing = await world.GetPickByIdHandler().Handle(
            new GetPickByIdQuery(Guid.NewGuid()), CancellationToken.None);
        missing.IsFailure.Should().BeTrue();
        missing.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task ListPicks_FiltersByWarehouseStatusOrderPicker()
    {
        var world = new World();
        var warehouseA = world.SeedWarehouse("WH-A");
        var warehouseB = world.SeedWarehouse("WH-B");
        var order = Guid.NewGuid();
        var picker = Guid.NewGuid();
        var pickA = world.SeedPick(warehouseA.Id, order, picker);
        world.SeedPick(warehouseA.Id);
        var pickB = world.SeedPick(warehouseB.Id, order);
        pickB.Start();

        var byWarehouse = await world.ListPicksHandler().Handle(
            new ListPicksQuery(new PaginationParams(1, 20), warehouseA.Id, null, null, null),
            CancellationToken.None);
        byWarehouse.Value!.Total.Should().Be(2);

        var byStatus = await world.ListPicksHandler().Handle(
            new ListPicksQuery(new PaginationParams(1, 20), null, Pick.InProgress, null, null),
            CancellationToken.None);
        byStatus.Value!.Total.Should().Be(1);
        byStatus.Value.Items[0].Id.Should().Be(pickB.Id);

        var byOrder = await world.ListPicksHandler().Handle(
            new ListPicksQuery(new PaginationParams(1, 20), null, null, order, null),
            CancellationToken.None);
        byOrder.Value!.Total.Should().Be(2);

        var byPicker = await world.ListPicksHandler().Handle(
            new ListPicksQuery(new PaginationParams(1, 20), null, null, null, picker),
            CancellationToken.None);
        byPicker.Value!.Total.Should().Be(1);
        byPicker.Value.Items[0].Id.Should().Be(pickA.Id);
    }

    [Fact]
    public async Task ListPickLines_ReturnsOnlyThatPicksLines()
    {
        var world = new World();
        var warehouse = world.SeedWarehouse("WH-001");
        var location = world.SeedLocation(warehouse.Id, "A-01");
        var pickA = world.SeedPick(warehouse.Id);
        var pickB = world.SeedPick(warehouse.Id);
        world.SeedPickLine(pickA.Id, location.Id, 2m);
        world.SeedPickLine(pickB.Id, location.Id, 4m);

        var lines = await world.ListPickLinesHandler().Handle(
            new ListPickLinesQuery(new PaginationParams(1, 20), pickA.Id),
            CancellationToken.None);

        lines.IsSuccess.Should().BeTrue();
        lines.Value!.Total.Should().Be(1);
        lines.Value.Items[0].PickId.Should().Be(pickA.Id);
    }

    [Fact]
    public async Task GetStockTransferById_Succeeds_NotFound()
    {
        var world = new World();
        var transfer = world.SeedTransfer("TRF-1001");

        var found = await world.GetStockTransferByIdHandler().Handle(
            new GetStockTransferByIdQuery(transfer.Id), CancellationToken.None);
        found.IsSuccess.Should().BeTrue();
        found.Value!.TransferNumber.Should().Be("TRF-1001");

        var missing = await world.GetStockTransferByIdHandler().Handle(
            new GetStockTransferByIdQuery(Guid.NewGuid()), CancellationToken.None);
        missing.IsFailure.Should().BeTrue();
        missing.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task ListStockTransfers_FiltersByStoresAndStatus()
    {
        var world = new World();
        var storeA = Guid.NewGuid();
        var storeB = Guid.NewGuid();
        var storeC = Guid.NewGuid();
        world.SeedTransfer("TRF-AB", storeA, storeB);
        world.SeedTransfer("TRF-AC", storeA, storeC);
        var transferBA = world.SeedTransfer("TRF-BA", storeB, storeA);
        world.SeedTransferLine(transferBA.Id, 1m);
        await world.DispatchStockTransferHandler().Handle(
            new DispatchStockTransferCommand(transferBA.Id), CancellationToken.None);

        var byFrom = await world.ListStockTransfersHandler().Handle(
            new ListStockTransfersQuery(new PaginationParams(1, 20), storeA, null, null),
            CancellationToken.None);
        byFrom.Value!.Total.Should().Be(2);

        var byTo = await world.ListStockTransfersHandler().Handle(
            new ListStockTransfersQuery(new PaginationParams(1, 20), null, storeA, null),
            CancellationToken.None);
        byTo.Value!.Total.Should().Be(1);
        byTo.Value.Items[0].Id.Should().Be(transferBA.Id);

        var byStatus = await world.ListStockTransfersHandler().Handle(
            new ListStockTransfersQuery(new PaginationParams(1, 20), null, null, StockTransfer.InTransit),
            CancellationToken.None);
        byStatus.Value!.Total.Should().Be(1);
        byStatus.Value.Items[0].Id.Should().Be(transferBA.Id);
    }

    [Fact]
    public async Task ListStockTransferLines_ReturnsOnlyThatTransfersLines()
    {
        var world = new World();
        var transferA = world.SeedTransfer("TRF-A");
        var transferB = world.SeedTransfer("TRF-B");
        world.SeedTransferLine(transferA.Id, 5m);
        world.SeedTransferLine(transferA.Id, 3m);
        world.SeedTransferLine(transferB.Id, 1m);

        var lines = await world.ListStockTransferLinesHandler().Handle(
            new ListStockTransferLinesQuery(new PaginationParams(1, 20), transferA.Id),
            CancellationToken.None);

        lines.IsSuccess.Should().BeTrue();
        lines.Value!.Total.Should().Be(2);
        lines.Value.Items.Should().OnlyContain(l => l.TransferId == transferA.Id);
    }

    // ------------------------------------------------------------------
    // Test world: handler factories + seeds.
    // ------------------------------------------------------------------

    private sealed class World
    {
        public FakeDatabase Db { get; } = new();
        public Guid TenantId { get; } = Guid.NewGuid();
        public RecordingOutboxWriter Outbox { get; } = new();
        public FakeUnitOfWork Uow { get; } = new();

        public FakeWarehouseRepository Warehouses { get; }
        public FakeStorageLocationRepository Locations { get; }
        public FakePutawayRepository Putaways { get; }
        public FakePutawayLineRepository PutawayLines { get; }
        public FakePickRepository Picks { get; }
        public FakePickLineRepository PickLines { get; }
        public FakeStockTransferRepository Transfers { get; }
        public FakeStockTransferLineRepository TransferLines { get; }

        public World()
        {
            Warehouses = new FakeWarehouseRepository(Db.Warehouses);
            Locations = new FakeStorageLocationRepository(Db.Locations);
            Putaways = new FakePutawayRepository(Db.Putaways);
            PutawayLines = new FakePutawayLineRepository(Db.PutawayLines);
            Picks = new FakePickRepository(Db.Picks);
            PickLines = new FakePickLineRepository(Db.PickLines);
            Transfers = new FakeStockTransferRepository(Db.Transfers);
            TransferLines = new FakeStockTransferLineRepository(Db.TransferLines);
        }

        public ITenantProvider Tenant => new FixedTenantProvider(TenantId);

        // -- handler factories -------------------------------------------

        public CreateWarehouseCommandHandler CreateWarehouseHandler() =>
            new(Warehouses, Uow, Outbox, Tenant);
        public UpdateWarehouseCommandHandler UpdateWarehouseHandler() => new(Warehouses, Uow);
        public DeleteWarehouseCommandHandler DeleteWarehouseHandler() =>
            new(Warehouses, Locations, Putaways, Picks, Uow);

        public CreateStorageLocationCommandHandler CreateStorageLocationHandler() =>
            new(Locations, Warehouses, Uow);
        public UpdateStorageLocationCommandHandler UpdateStorageLocationHandler() =>
            new(Locations, Uow);
        public DeleteStorageLocationCommandHandler DeleteStorageLocationHandler() =>
            new(Locations, PutawayLines, PickLines, Uow);

        public CreatePutawayCommandHandler CreatePutawayHandler() =>
            new(Putaways, Warehouses, Uow);
        public StartPutawayCommandHandler StartPutawayHandler() => new(Putaways, Uow);
        public AddPutawayLineCommandHandler AddPutawayLineHandler() =>
            new(Putaways, PutawayLines, Locations, Uow);
        public RemovePutawayLineCommandHandler RemovePutawayLineHandler() =>
            new(Putaways, PutawayLines, Uow);
        public CompletePutawayCommandHandler CompletePutawayHandler() =>
            new(Putaways, PutawayLines, Uow, Outbox, Tenant);

        public CreatePickCommandHandler CreatePickHandler() => new(Picks, Warehouses, Uow);
        public StartPickCommandHandler StartPickHandler() => new(Picks, Uow);
        public AddPickLineCommandHandler AddPickLineHandler() =>
            new(Picks, PickLines, Locations, Uow);
        public RemovePickLineCommandHandler RemovePickLineHandler() =>
            new(Picks, PickLines, Uow);
        public CompletePickCommandHandler CompletePickHandler() =>
            new(Picks, PickLines, Uow, Outbox, Tenant);
        public CancelPickCommandHandler CancelPickHandler() => new(Picks, Uow);

        public CreateStockTransferCommandHandler CreateStockTransferHandler() =>
            new(Transfers, Uow);
        public AddStockTransferLineCommandHandler AddStockTransferLineHandler() =>
            new(Transfers, TransferLines, Uow);
        public RemoveStockTransferLineCommandHandler RemoveStockTransferLineHandler() =>
            new(Transfers, TransferLines, Uow);
        public DispatchStockTransferCommandHandler DispatchStockTransferHandler() =>
            new(Transfers, TransferLines, Uow, Outbox, Tenant);
        public ReceiveStockTransferCommandHandler ReceiveStockTransferHandler() =>
            new(Transfers, TransferLines, Uow, Outbox, Tenant);
        public CancelStockTransferCommandHandler CancelStockTransferHandler() =>
            new(Transfers, Uow);

        public GetWarehouseByIdQueryHandler GetWarehouseByIdHandler() => new(Warehouses);
        public ListWarehousesQueryHandler ListWarehousesHandler() => new(Warehouses);
        public GetStorageLocationByIdQueryHandler GetStorageLocationByIdHandler() => new(Locations);
        public ListStorageLocationsQueryHandler ListStorageLocationsHandler() => new(Locations);
        public GetPutawayByIdQueryHandler GetPutawayByIdHandler() => new(Putaways);
        public ListPutawaysQueryHandler ListPutawaysHandler() => new(Putaways);
        public ListPutawayLinesQueryHandler ListPutawayLinesHandler() => new(PutawayLines);
        public GetPickByIdQueryHandler GetPickByIdHandler() => new(Picks);
        public ListPicksQueryHandler ListPicksHandler() => new(Picks);
        public ListPickLinesQueryHandler ListPickLinesHandler() => new(PickLines);
        public GetStockTransferByIdQueryHandler GetStockTransferByIdHandler() => new(Transfers);
        public ListStockTransfersQueryHandler ListStockTransfersHandler() => new(Transfers);
        public ListStockTransferLinesQueryHandler ListStockTransferLinesHandler() => new(TransferLines);

        // -- seeds ---------------------------------------------------------

        public Domain.Warehouse SeedWarehouse(string code, Guid? storeId = null)
        {
            var warehouse = Domain.Warehouse.Create(code, "Warehouse " + code, storeId, null).Value!;
            Warehouses.Add(warehouse);
            return warehouse;
        }

        public StorageLocation SeedLocation(Guid warehouseId, string code, string? zone = null)
        {
            var location = StorageLocation.Create(warehouseId, code, zone, 100m).Value!;
            Locations.Add(location);
            return location;
        }

        public Putaway SeedPutaway(Guid warehouseId, Guid? grnId = null)
        {
            var putaway = Putaway.Create(grnId ?? Guid.NewGuid(), warehouseId, Today).Value!;
            Putaways.Add(putaway);
            return putaway;
        }

        public PutawayLine SeedPutawayLine(Guid putawayId, Guid locationId, decimal qty,
            Guid? skuId = null)
        {
            var line = PutawayLine.Create(putawayId, skuId ?? Guid.NewGuid(), locationId, qty).Value!;
            PutawayLines.Add(line);
            return line;
        }

        public async Task<PutawayResponse> SeedCompletedPutawayAsync(Guid warehouseId, Guid locationId)
        {
            var putaway = SeedPutaway(warehouseId);
            SeedPutawayLine(putaway.Id, locationId, 5m);
            var started = await StartPutawayHandler().Handle(
                new StartPutawayCommand(putaway.Id), CancellationToken.None);
            if (started.IsFailure)
            {
                throw new InvalidOperationException(
                    $"Test seed failed: {started.Error!.Code} — {started.Error.Message}");
            }

            var completed = await CompletePutawayHandler().Handle(
                new CompletePutawayCommand(putaway.Id), CancellationToken.None);
            if (completed.IsFailure)
            {
                throw new InvalidOperationException(
                    $"Test seed failed: {completed.Error!.Code} — {completed.Error.Message}");
            }

            return completed.Value!;
        }

        public Pick SeedPick(Guid warehouseId, Guid? orderId = null, Guid? picker = null)
        {
            var pick = Pick.Create(orderId ?? Guid.NewGuid(), warehouseId, picker).Value!;
            Picks.Add(pick);
            return pick;
        }

        public PickLine SeedPickLine(Guid pickId, Guid locationId, decimal qtyPicked,
            Guid? skuId = null)
        {
            var line = PickLine.Create(pickId, skuId ?? Guid.NewGuid(), locationId, qtyPicked).Value!;
            PickLines.Add(line);
            return line;
        }

        public async Task<PickResponse> SeedCompletedPickAsync(Guid warehouseId, Guid locationId)
        {
            var pick = SeedPick(warehouseId);
            SeedPickLine(pick.Id, locationId, 2m);
            var started = await StartPickHandler().Handle(
                new StartPickCommand(pick.Id), CancellationToken.None);
            if (started.IsFailure)
            {
                throw new InvalidOperationException(
                    $"Test seed failed: {started.Error!.Code} — {started.Error.Message}");
            }

            var completed = await CompletePickHandler().Handle(
                new CompletePickCommand(pick.Id), CancellationToken.None);
            if (completed.IsFailure)
            {
                throw new InvalidOperationException(
                    $"Test seed failed: {completed.Error!.Code} — {completed.Error.Message}");
            }

            return completed.Value!;
        }

        public StockTransfer SeedTransfer(string number, Guid? fromStoreId = null,
            Guid? toStoreId = null)
        {
            var transfer = StockTransfer.Create(number, fromStoreId ?? Guid.NewGuid(),
                toStoreId ?? Guid.NewGuid(), null).Value!;
            Transfers.Add(transfer);
            return transfer;
        }

        public StockTransferLine SeedTransferLine(Guid transferId, decimal qty, Guid? skuId = null)
        {
            var line = StockTransferLine.Create(transferId, skuId ?? Guid.NewGuid(), qty).Value!;
            TransferLines.Add(line);
            return line;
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
    public List<Domain.Warehouse> Warehouses { get; } = new();
    public List<StorageLocation> Locations { get; } = new();
    public List<Putaway> Putaways { get; } = new();
    public List<PutawayLine> PutawayLines { get; } = new();
    public List<Pick> Picks { get; } = new();
    public List<PickLine> PickLines { get; } = new();
    public List<StockTransfer> Transfers { get; } = new();
    public List<StockTransferLine> TransferLines { get; } = new();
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
internal sealed class FakeWarehouseRepository : InMemoryRepository<Domain.Warehouse>, IWarehouseRepository
{
    public FakeWarehouseRepository(List<Domain.Warehouse> store) : base(store)
    {
    }
}

internal sealed class FakeStorageLocationRepository : InMemoryRepository<StorageLocation>, IStorageLocationRepository
{
    public FakeStorageLocationRepository(List<StorageLocation> store) : base(store)
    {
    }
}

internal sealed class FakePutawayRepository : InMemoryRepository<Putaway>, IPutawayRepository
{
    public FakePutawayRepository(List<Putaway> store) : base(store)
    {
    }
}

internal sealed class FakePutawayLineRepository : InMemoryRepository<PutawayLine>, IPutawayLineRepository
{
    public FakePutawayLineRepository(List<PutawayLine> store) : base(store)
    {
    }
}

internal sealed class FakePickRepository : InMemoryRepository<Pick>, IPickRepository
{
    public FakePickRepository(List<Pick> store) : base(store)
    {
    }
}

internal sealed class FakePickLineRepository : InMemoryRepository<PickLine>, IPickLineRepository
{
    public FakePickLineRepository(List<PickLine> store) : base(store)
    {
    }
}

internal sealed class FakeStockTransferRepository : InMemoryRepository<StockTransfer>, IStockTransferRepository
{
    public FakeStockTransferRepository(List<StockTransfer> store) : base(store)
    {
    }
}

internal sealed class FakeStockTransferLineRepository : InMemoryRepository<StockTransferLine>, IStockTransferLineRepository
{
    public FakeStockTransferLineRepository(List<StockTransferLine> store) : base(store)
    {
    }
}

internal sealed class FakeLocationBalanceRepository : InMemoryRepository<LocationBalance>, ILocationBalanceRepository
{
    public FakeLocationBalanceRepository(List<LocationBalance> store) : base(store) { }
    public Task<LocationBalance?> GetAsync(Guid warehouseId, Guid locationId, Guid skuId, CancellationToken ct = default)
        => Task.FromResult(Items.FirstOrDefault(b => b.WarehouseId == warehouseId && b.LocationId == locationId && b.SkuId == skuId));
}
internal sealed class FakeShortPickExceptionRepository : InMemoryRepository<ShortPickException>, IShortPickExceptionRepository
{
    public FakeShortPickExceptionRepository(List<ShortPickException> store) : base(store) { }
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
