using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using Anaya.Warehouse.Application;
using Anaya.Warehouse.Application.Commands.Picks;
using Anaya.Warehouse.Application.Commands.Putaways;
using Anaya.Warehouse.Application.Commands.StockTransfers;
using Anaya.Warehouse.Application.Commands.StorageLocations;
using Anaya.Warehouse.Application.Commands.Warehouses;
using Anaya.Warehouse.Domain;
using Anaya.Warehouse.Infrastructure;
using Anaya.Warehouse.Infrastructure.Repositories;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Anaya.Warehouse.Tests;

/// <summary>
/// Database-gated tests (skipped unless WAREHOUSE_TEST_CONNECTION is set).
/// These prove what the in-memory handler tests cannot: the real EF
/// repositories round-trip through PostgreSQL, the DDL unique constraints
/// (warehouse code per tenant, transfer number globally, idempotency key)
/// and foreign keys are enforced by the database, the tenant query filter
/// hides other tenants' rows, and the real <c>EfInboxStore</c> records an
/// event id exactly once — the second recording returns false.
///
/// The schema is sql/07_warehouse.sql (10 tables, schema "warehouse"),
/// run by Babi — never by EF migrations. These tests assume it is already
/// applied to the database WAREHOUSE_TEST_CONNECTION points at.
/// </summary>
public sealed class WarehouseDbTests : IClassFixture<TestFixture>
{
    private readonly TestFixture _fixture;

    public WarehouseDbTests(TestFixture fixture)
    {
        _fixture = fixture;
    }

    [RequiresPostgres]
    public async Task Warehouse_RoundTrips_ThroughRealRepositories_TenantStamped()
    {
        var code = "WH-" + Guid.NewGuid().ToString("N")[..8];

        using (var db = _fixture.CreateDbContext())
        {
            var handler = new CreateWarehouseCommandHandler(
                new WarehouseRepository(db), db,
                new OutboxWriter(db, new FixedTenantProvider(_fixture.TenantId)),
                new FixedTenantProvider(_fixture.TenantId));

            var result = await handler.Handle(
                new CreateWarehouseCommand(new CreateWarehouseRequest(code, "Main", null, null)),
                CancellationToken.None);
            result.IsSuccess.Should().BeTrue();
        }

        // A fresh context re-reads from the database: the row exists, the
        // tenant was stamped by SaveChangesAsync, and the outbox row is
        // PENDING with the real aggregate id.
        using (var db = _fixture.CreateDbContext())
        {
            var warehouse = await db.Warehouses.FirstOrDefaultAsync(w => w.Code == code);
            warehouse.Should().NotBeNull();
            warehouse!.TenantId.Should().Be(_fixture.TenantId);
            warehouse.Name.Should().Be("Main");
            warehouse.Version.Should().Be(1);

            var outbox = await db.OutboxEvents
                .Where(e => e.AggregateId == warehouse.Id)
                .ToListAsync();
            outbox.Should().ContainSingle();
            outbox[0].EventType.Should().Be(nameof(WarehouseCreated));
            outbox[0].Status.Should().Be("PENDING");
            outbox[0].TenantId.Should().Be(_fixture.TenantId);
        }
    }

    [RequiresPostgres]
    public async Task FullFlow_PutawayPickTransfer_ThroughRealRepositories()
    {
        var code = "WH-" + Guid.NewGuid().ToString("N")[..8];
        var storeA = Guid.NewGuid();
        var storeB = Guid.NewGuid();
        var number = "TRF-" + Guid.NewGuid().ToString("N")[..8];

        Guid warehouseId;
        Guid locationId;
        Guid putawayId;
        Guid pickId;
        Guid transferId;
        Guid transferLineId;

        using (var db = _fixture.CreateDbContext())
        {
            var tenant = new FixedTenantProvider(_fixture.TenantId);
            var outbox = new OutboxWriter(db, tenant);
            var warehouses = new WarehouseRepository(db);
            var locations = new StorageLocationRepository(db);
            var putaways = new PutawayRepository(db);
            var putawayLines = new PutawayLineRepository(db);
            var picks = new PickRepository(db);
            var pickLines = new PickLineRepository(db);
            var transfers = new StockTransferRepository(db);
            var transferLines = new StockTransferLineRepository(db);

            var warehouse = await new CreateWarehouseCommandHandler(warehouses, db, outbox, tenant)
                .Handle(new CreateWarehouseCommand(new CreateWarehouseRequest(code, "Main", null, null)),
                    CancellationToken.None);
            warehouse.IsSuccess.Should().BeTrue();
            warehouseId = warehouse.Value!.Id;

            var location = await new CreateStorageLocationCommandHandler(locations, warehouses, db)
                .Handle(new CreateStorageLocationCommand(new CreateStorageLocationRequest(
                    warehouseId, "A-01", "Zone A", 100m)), CancellationToken.None);
            location.IsSuccess.Should().BeTrue();
            locationId = location.Value!.Id;

            var putaway = await new CreatePutawayCommandHandler(putaways, warehouses, db)
                .Handle(new CreatePutawayCommand(new CreatePutawayRequest(
                    Guid.NewGuid(), warehouseId, DateOnly.FromDateTime(DateTime.UtcNow))),
                    CancellationToken.None);
            putaway.IsSuccess.Should().BeTrue();
            putawayId = putaway.Value!.Id;

            var putawayLine = await new AddPutawayLineCommandHandler(putaways, putawayLines, locations, db)
                .Handle(new AddPutawayLineCommand(putawayId,
                    new AddPutawayLineRequest(Guid.NewGuid(), locationId, 5m)),
                    CancellationToken.None);
            putawayLine.IsSuccess.Should().BeTrue();

            var startedPutaway = await new StartPutawayCommandHandler(putaways, db)
                .Handle(new StartPutawayCommand(putawayId), CancellationToken.None);
            startedPutaway.IsSuccess.Should().BeTrue();

            var completedPutaway = await new CompletePutawayCommandHandler(putaways, putawayLines, db, outbox, tenant)
                .Handle(new CompletePutawayCommand(putawayId), CancellationToken.None);
            completedPutaway.IsSuccess.Should().BeTrue();
            completedPutaway.Value!.Status.Should().Be(Putaway.Completed);

            var pick = await new CreatePickCommandHandler(picks, warehouses, db)
                .Handle(new CreatePickCommand(new CreatePickRequest(
                    Guid.NewGuid(), warehouseId, null)), CancellationToken.None);
            pick.IsSuccess.Should().BeTrue();
            pickId = pick.Value!.Id;

            var pickLine = await new AddPickLineCommandHandler(picks, pickLines, locations, db)
                .Handle(new AddPickLineCommand(pickId,
                    new AddPickLineRequest(Guid.NewGuid(), locationId, 2m)),
                    CancellationToken.None);
            pickLine.IsSuccess.Should().BeTrue();

            var startedPick = await new StartPickCommandHandler(picks, db)
                .Handle(new StartPickCommand(pickId), CancellationToken.None);
            startedPick.IsSuccess.Should().BeTrue();

            var completedPick = await new CompletePickCommandHandler(picks, pickLines, db, outbox, tenant)
                .Handle(new CompletePickCommand(pickId), CancellationToken.None);
            completedPick.IsSuccess.Should().BeTrue();
            completedPick.Value!.Status.Should().Be(Pick.Completed);

            var transfer = await new CreateStockTransferCommandHandler(transfers, db)
                .Handle(new CreateStockTransferCommand(new CreateStockTransferRequest(
                    number, storeA, storeB, null)), CancellationToken.None);
            transfer.IsSuccess.Should().BeTrue();
            transferId = transfer.Value!.Id;

            var transferLine = await new AddStockTransferLineCommandHandler(transfers, transferLines, db)
                .Handle(new AddStockTransferLineCommand(transferId,
                    new AddStockTransferLineRequest(Guid.NewGuid(), 5m)),
                    CancellationToken.None);
            transferLine.IsSuccess.Should().BeTrue();
            transferLineId = transferLine.Value!.Id;

            var dispatched = await new DispatchStockTransferCommandHandler(transfers, transferLines, db, outbox, tenant)
                .Handle(new DispatchStockTransferCommand(transferId), CancellationToken.None);
            dispatched.IsSuccess.Should().BeTrue();
            dispatched.Value!.Status.Should().Be(StockTransfer.InTransit);

            // Short receipt: 4 of 5 arrive.
            var received = await new ReceiveStockTransferCommandHandler(transfers, transferLines, db, outbox, tenant)
                .Handle(new ReceiveStockTransferCommand(transferId,
                    new ReceiveStockTransferRequest(new[]
                    {
                        new ReceiveStockTransferLineRequest(transferLineId, 4m),
                    })), CancellationToken.None);
            received.IsSuccess.Should().BeTrue();
            received.Value!.Status.Should().Be(StockTransfer.Received);
        }

        using (var db = _fixture.CreateDbContext())
        {
            var putaway = await db.Putaways.FirstAsync(p => p.Id == putawayId);
            putaway.Status.Should().Be(Putaway.Completed);

            var pick = await db.Picks.FirstAsync(p => p.Id == pickId);
            pick.Status.Should().Be(Pick.Completed);

            var transfer = await db.StockTransfers.FirstAsync(t => t.Id == transferId);
            transfer.Status.Should().Be(StockTransfer.Received);

            var line = await db.StockTransferLines.FirstAsync(l => l.Id == transferLineId);
            line.Qty.Should().Be(5m);
            line.QtyReceived.Should().Be(4m);

            var events = await db.OutboxEvents
                .Where(e => e.TenantId == _fixture.TenantId)
                .Select(e => e.EventType)
                .ToListAsync();
            events.Should().Contain(nameof(WarehouseCreated));
            events.Should().Contain(nameof(WarehousePutawayCompleted));
            events.Should().Contain(nameof(WarehousePickCompleted));
            events.Should().Contain(nameof(WarehouseStockTransferDispatched));
            events.Should().Contain(nameof(WarehouseStockTransferReceived));
        }
    }

    [RequiresPostgres]
    public async Task WarehouseCode_UniquePerTenant_EnforcedByDatabase()
    {
        var code = "WH-" + Guid.NewGuid().ToString("N")[..8];

        using (var db = _fixture.CreateDbContext())
        {
            db.Warehouses.Add(Domain.Warehouse.Create(code, "First", null, null).Value!);
            await db.SaveChangesAsync();

            db.Warehouses.Add(Domain.Warehouse.Create(code, "Second", null, null).Value!);
            var act = async () => await db.SaveChangesAsync();
            await act.Should().ThrowAsync<DbUpdateException>();
        }
    }

    [RequiresPostgres]
    public async Task TransferNumber_GloballyUnique_And_IdempotencyKey_Unique_EnforcedByDatabase()
    {
        var number = "TRF-" + Guid.NewGuid().ToString("N")[..8];
        var key = "key-" + Guid.NewGuid().ToString("N")[..8];

        using (var db = _fixture.CreateDbContext())
        {
            db.StockTransfers.Add(StockTransfer.Create(number, Guid.NewGuid(), Guid.NewGuid(), key).Value!);
            await db.SaveChangesAsync();

            // Same transfer number, different key.
            db.StockTransfers.Add(StockTransfer.Create(number, Guid.NewGuid(), Guid.NewGuid(), null).Value!);
            var byNumber = async () => await db.SaveChangesAsync();
            await byNumber.Should().ThrowAsync<DbUpdateException>();
        }

        using (var db = _fixture.CreateDbContext())
        {
            // Same idempotency key, different number.
            db.StockTransfers.Add(StockTransfer.Create(
                "TRF-" + Guid.NewGuid().ToString("N")[..8], Guid.NewGuid(), Guid.NewGuid(), key).Value!);
            var byKey = async () => await db.SaveChangesAsync();
            await byKey.Should().ThrowAsync<DbUpdateException>();
        }
    }

    [RequiresPostgres]
    public async Task ForeignKeys_EnforcedByDatabase()
    {
        using (var db = _fixture.CreateDbContext())
        {
            // A location for a warehouse that does not exist.
            db.StorageLocations.Add(StorageLocation.Create(Guid.NewGuid(), "A-01", null, null).Value!);
            var byWarehouse = async () => await db.SaveChangesAsync();
            await byWarehouse.Should().ThrowAsync<DbUpdateException>();
        }

        using (var db = _fixture.CreateDbContext())
        {
            // A putaway line for a putaway that does not exist.
            db.PutawayLines.Add(PutawayLine.Create(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 1m).Value!);
            var byPutaway = async () => await db.SaveChangesAsync();
            await byPutaway.Should().ThrowAsync<DbUpdateException>();
        }
    }

    [RequiresPostgres]
    public async Task TenantFilter_HidesOtherTenantRows()
    {
        var code = "WH-" + Guid.NewGuid().ToString("N")[..8];
        var otherTenant = Guid.NewGuid();

        using (var db = _fixture.CreateDbContext())
        {
            db.Warehouses.Add(Domain.Warehouse.Create(code, "Mine", null, null).Value!);
            await db.SaveChangesAsync();
        }

        // The other tenant's context cannot see the fixture tenant's row…
        // (no count assertion here: the shared database may hold other
        // tenants' rows from other runs — only this code's visibility matters).
        using (var db = _fixture.CreateDbContext(otherTenant))
        {
            var hidden = await db.Warehouses.FirstOrDefaultAsync(w => w.Code == code);
            hidden.Should().BeNull();

            db.Warehouses.Add(Domain.Warehouse.Create(code, "Theirs", null, null).Value!);
            await db.SaveChangesAsync();
        }

        // …and the fixture tenant cannot see the other tenant's row — the
        // same code coexists because the unique index is per tenant.
        using (var db = _fixture.CreateDbContext())
        {
            var mine = await db.Warehouses.FirstOrDefaultAsync(w => w.Code == code);
            mine.Should().NotBeNull();
            mine!.Name.Should().Be("Mine");
        }
    }

    [RequiresPostgres]
    public async Task EfInboxStore_RecordsEventExactlyOnce()
    {
        using (var db = _fixture.CreateDbContext())
        {
            var store = new EfInboxStore(db);

            var first = await store.TryRecordAsync("WarehouseTest:1", _fixture.TenantId);
            first.Should().BeTrue();

            var redelivery = await store.TryRecordAsync("WarehouseTest:1", _fixture.TenantId);
            redelivery.Should().BeFalse();

            var other = await store.TryRecordAsync("WarehouseTest:2", _fixture.TenantId);
            other.Should().BeTrue();

            await db.SaveChangesAsync();
        }

        using (var db = _fixture.CreateDbContext())
        {
            var rows = await db.InboxEvents
                .Where(e => e.EventId.StartsWith("WarehouseTest:"))
                .ToListAsync();
            rows.Should().HaveCount(2);
            // EfInboxStore stamps PROCESSED at record time (the caller saves).
            rows.Should().OnlyContain(e => e.Status == "PROCESSED");
        }
    }
}
