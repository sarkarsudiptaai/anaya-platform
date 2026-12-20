using Anaya.Inventory.Application;
using Anaya.Inventory.Application.Commands.Handheld;
using Anaya.Inventory.Application.Consumers;
using Anaya.Inventory.Application.Services;
using Anaya.Inventory.Domain;
using Anaya.Shared.Contracts;
using FluentAssertions;
using Xunit;

namespace Anaya.Inventory.Tests;

/// <summary>Slice 7 S-E6.4/S-E6.9: scan-to-register deduction against
/// governed availability, offline COUNT (blind, no auto-post) and
/// SCAN_DEDUCT consumers, recount tolerance.</summary>
public sealed class Slice7HandheldTests
{
    private static readonly Guid TenantId = Guid.NewGuid();
    private static readonly Guid StoreId = Guid.NewGuid();
    private static readonly Guid SkuId = Guid.NewGuid();

    private sealed class World
    {
        public List<InventoryLedger> Ledger { get; } = new();
        public List<StockBalance> Balances { get; } = new();
        public List<CycleCount> Counts { get; } = new();
        public List<CycleCountLine> CountLines { get; } = new();
        public FakeInventoryLedgerRepository LedgerRepo { get; }
        public FakeStockBalanceRepository BalanceRepo { get; }
        public StockPostingService Posting { get; }

        public World(decimal physical, decimal reserved = 0m)
        {
            LedgerRepo = new FakeInventoryLedgerRepository(Ledger);
            BalanceRepo = new FakeStockBalanceRepository(Balances);
            Posting = new StockPostingService(LedgerRepo, BalanceRepo);
            var balance = StockBalance.Create(SkuId, StoreId).Value!;
            balance.TenantId = TenantId;
            if (physical > 0) balance.Receive(physical);
            if (reserved > 0) balance.Reserve(reserved);
            Balances.Add(balance);
        }

        public StockBalance Balance => Balances[0];
    }

    [Fact]
    public async Task ScanDeduct_LastUnitWins_SecondScanFails_ReplayIdempotent()
    {
        var world = new World(physical: 1m);
        var handler = new ScanDeductCommandHandler(world.LedgerRepo,
            world.BalanceRepo, world.Posting, new FakeUnitOfWork());

        var first = await handler.Handle(new ScanDeductCommand(
            new ScanDeductRequest(SkuId, StoreId, 1m, "scan-1")), default);
        first.IsSuccess.Should().BeTrue(first.Error?.Message);
        first.Value!.AvailableQty.Should().Be(0m);
        world.Balance.PhysicalQty.Should().Be(0m);

        var second = await handler.Handle(new ScanDeductCommand(
            new ScanDeductRequest(SkuId, StoreId, 1m, "scan-2")), default);
        second.IsFailure.Should().BeTrue();
        world.Balance.PhysicalQty.Should().Be(0m);

        var replay = await handler.Handle(new ScanDeductCommand(
            new ScanDeductRequest(SkuId, StoreId, 1m, "scan-1")), default);
        replay.IsSuccess.Should().BeTrue();
        replay.Value!.WasReplay.Should().BeTrue();
        world.Ledger.Count(l => l.DocumentType == "HANDHELD_REGISTER")
            .Should().Be(1);
    }

    [Fact]
    public async Task ScanDeduct_NeverTakesReservedStock()
    {
        var world = new World(physical: 5m, reserved: 5m);
        var handler = new ScanDeductCommandHandler(world.LedgerRepo,
            world.BalanceRepo, world.Posting, new FakeUnitOfWork());
        var result = await handler.Handle(new ScanDeductCommand(
            new ScanDeductRequest(SkuId, StoreId, 1m, "scan-r")), default);
        result.IsFailure.Should().BeTrue();
        world.Balance.PhysicalQty.Should().Be(5m);
        world.Balance.ReservedQty.Should().Be(5m);
    }

    [Fact]
    public async Task OfflineCount_BlindSnapshot_CompletesForReview_NoAutoPost()
    {
        var world = new World(physical: 10m);
        var handler = new PosOfflineDocumentIngestedHandler(
            new FakeInboxStore(),
            new FakeCycleCountRepository(world.Counts),
            new FakeCycleCountLineRepository(world.CountLines),
            world.BalanceRepo, world.Posting, new FakeUnitOfWork());
        var evt = new PosOfflineDocumentIngested(TenantId, Guid.NewGuid(),
            Guid.NewGuid(), StoreId, "COUNT", Guid.NewGuid(), 1, 0m, null,
            DateTimeOffset.UtcNow,
            new[] { new PosOfflineDocumentLineItem(SkuId, 7m) },
            Guid.NewGuid());

        (await handler.HandleAsync(evt)).IsSuccess.Should().BeTrue();
        world.Counts.Should().HaveCount(1);
        world.Counts[0].Status.Should().Be(CycleCount.Completed);
        world.CountLines.Should().HaveCount(1);
        world.CountLines[0].SystemQty.Should().Be(10m);
        world.CountLines[0].CountedQty.Should().Be(7m);
        // Variance is NOT auto-posted: physical unchanged until a person posts.
        world.Balance.PhysicalQty.Should().Be(10m);

        // Redelivery is a no-op (inbox).
        (await handler.HandleAsync(evt)).IsSuccess.Should().BeTrue();
        world.Counts.Should().HaveCount(1);
    }

    [Fact]
    public async Task OfflineScanDeduct_OversellFailsWholeDocument()
    {
        var world = new World(physical: 2m);
        var handler = new PosOfflineDocumentIngestedHandler(
            new FakeInboxStore(),
            new FakeCycleCountRepository(world.Counts),
            new FakeCycleCountLineRepository(world.CountLines),
            world.BalanceRepo, world.Posting, new FakeUnitOfWork());
        var evt = new PosOfflineDocumentIngested(TenantId, Guid.NewGuid(),
            Guid.NewGuid(), StoreId, "SCAN_DEDUCT", Guid.NewGuid(), 1, 0m,
            null, DateTimeOffset.UtcNow,
            new[] { new PosOfflineDocumentLineItem(SkuId, 3m) },
            Guid.NewGuid());

        var result = await handler.HandleAsync(evt);
        result.IsFailure.Should().BeTrue();
        world.Balance.PhysicalQty.Should().Be(2m);
        world.Ledger.Should().BeEmpty();
    }

    [Fact]
    public void RecountTolerance_MaxOfTwoUnitsOrFivePercent()
    {
        ListRecountQueueQueryHandler.ToleranceFor(10m).Should().Be(2m);
        ListRecountQueueQueryHandler.ToleranceFor(100m).Should().Be(5m);
    }
}
