using Anaya.Shared.Kernel;
using Anaya.Warehouse.Application;
using Anaya.Warehouse.Application.Commands.Picks;
using Anaya.Warehouse.Application.Commands.StockTransfers;
using Anaya.Warehouse.Domain;
using FluentAssertions;
using Xunit;

namespace Anaya.Warehouse.Tests;

/// <summary>Slice 7 S-E6.5: scan-to-pick location/product verification,
/// accumulation + carton + short-pick prompt; dispatch only against the
/// scanned manifest.</summary>
public sealed class Slice7HandheldTests
{
    private static readonly Guid WarehouseId = Guid.NewGuid();
    private static readonly Guid SkuId = Guid.NewGuid();

    private sealed class World
    {
        public List<Pick> Picks { get; } = new();
        public List<PickLine> Lines { get; } = new();
        public List<StorageLocation> Locations { get; } = new();
        public Pick Pick { get; }
        public StorageLocation Location { get; }

        public World()
        {
            Pick = Pick.Create(Guid.NewGuid(), WarehouseId, null).Value!;
            Picks.Add(Pick);
            Location = StorageLocation.Create(WarehouseId, "A-01", null, null)
                .Value!;
            Locations.Add(Location);
        }

        public ScanPickCommandHandler ScanHandler() => new(
            new FakePickRepository(Picks), new FakePickLineRepository(Lines),
            new FakeStorageLocationRepository(Locations),
            new FakeUnitOfWork());
    }

    [Fact]
    public async Task ScanPick_WrongProductBlocked_AccumulatesWithCarton()
    {
        var world = new World();
        var handler = world.ScanHandler();

        var wrong = await handler.Handle(new ScanPickCommand(world.Pick.Id,
            new ScanPickRequest(Guid.NewGuid(), 1m, LocationCode: "A-01",
                ExpectedSkuId: SkuId)), default);
        wrong.IsFailure.Should().BeTrue();
        world.Lines.Should().BeEmpty();

        var first = await handler.Handle(new ScanPickCommand(world.Pick.Id,
            new ScanPickRequest(SkuId, 2m, LocationCode: "A-01",
                QtyOrdered: 5m, CartonCode: "CTN-1",
                ExpectedSkuId: SkuId)), default);
        first.IsSuccess.Should().BeTrue(first.Error?.Message);
        first.Value!.IsShortPick.Should().BeTrue();
        first.Value.ShortPickPrompt.Should().NotBeNullOrEmpty();

        var second = await handler.Handle(new ScanPickCommand(world.Pick.Id,
            new ScanPickRequest(SkuId, 3m, LocationCode: "A-01",
                QtyOrdered: 5m, CartonCode: "CTN-1",
                ExpectedSkuId: SkuId)), default);
        second.IsSuccess.Should().BeTrue();
        second.Value!.Line.QtyPicked.Should().Be(5m);
        second.Value.Line.CartonCode.Should().Be("CTN-1");
        second.Value.IsShortPick.Should().BeFalse();
        world.Lines.Should().HaveCount(1);
        world.Pick.Status.Should().Be(Pick.InProgress);
    }

    [Fact]
    public async Task ScanPick_LocationFromAnotherWarehouseBlocked()
    {
        var world = new World();
        var foreign = StorageLocation.Create(Guid.NewGuid(), "Z-99", null,
            null).Value!;
        world.Locations.Add(foreign);
        var result = await world.ScanHandler().Handle(
            new ScanPickCommand(world.Pick.Id,
                new ScanPickRequest(SkuId, 1m, LocationId: foreign.Id)),
            default);
        result.IsFailure.Should().BeTrue();
        world.Lines.Should().BeEmpty();
    }

    [Fact]
    public async Task Dispatch_ScannedManifestMustMatchExactly()
    {
        var transfers = new List<StockTransfer>();
        var lines = new List<StockTransferLine>();
        var transfer = StockTransfer.Create("TR-HH-1", Guid.NewGuid(),
            Guid.NewGuid(), null).Value!;
        transfers.Add(transfer);
        lines.Add(StockTransferLine.Create(transfer.Id, SkuId, 4m).Value!);
        var handler = new DispatchStockTransferCommandHandler(
            new FakeStockTransferRepository(transfers),
            new FakeStockTransferLineRepository(lines),
            new FakeUnitOfWork(), new RecordingOutboxWriter(),
            new FixedTenantProvider(Guid.NewGuid()));

        var mismatch = await handler.Handle(
            new DispatchStockTransferCommand(transfer.Id,
                new[] { new DispatchScanLine(SkuId, 3m) }), default);
        mismatch.IsFailure.Should().BeTrue();

        var exact = await handler.Handle(
            new DispatchStockTransferCommand(transfer.Id,
                new[] { new DispatchScanLine(SkuId, 4m) }), default);
        exact.IsSuccess.Should().BeTrue(exact.Error?.Message);
    }
}
