using Anaya.Inventory.Application;
using Anaya.Inventory.Application.Commands.Allocations;
using Anaya.Inventory.Application.Commands.Batches;
using Anaya.Inventory.Application.Commands.Depth;
using Anaya.Inventory.Application.Queries.Depth;
using Anaya.Inventory.Application.Services;
using Anaya.Inventory.Domain;
using Anaya.Shared.Kernel;
using FluentAssertions;
using Xunit;
namespace Anaya.Inventory.Tests;

/// <summary>Slice 8 inventory depth: in-transit/allocation receipt, batch
/// balances/FEFO/recall, WAC valuation/COGS, reservation partial release,
/// adjustment SoD/tier, allocation policy.</summary>
public sealed class Slice8DepthTests
{
    private static readonly Guid TenantId = Guid.NewGuid();
    private static readonly Guid SkuId = Guid.NewGuid();
    private static readonly Guid StoreA = Guid.NewGuid();
    private static readonly Guid StoreB = Guid.NewGuid();

    private sealed class World
    {
        public List<InventoryLedger> Ledger { get; } = new();
        public List<StockBalance> Balances { get; } = new();
        public List<Batch> Batches { get; } = new();
        public List<BatchBalance> BatchBalances { get; } = new();
        public List<StockValuation> Valuations { get; } = new();
        public List<CogsSnapshot> Cogs { get; } = new();
        public List<StockAllocation> Allocations { get; } = new();
        public List<StockReservation> Reservations { get; } = new();
        public FakeStockBalanceRepository BalanceRepo { get; }
        public StockPostingService Posting { get; }
        public RecordingOutboxWriter Outbox { get; } = new();
        public FakeUnitOfWork Uow { get; } = new();
        public ITenantProvider Tenant => new FixedTenantProvider(TenantId);
        public World()
        {
            BalanceRepo = new FakeStockBalanceRepository(Balances);
            Posting = new StockPostingService(
                new FakeInventoryLedgerRepository(Ledger), BalanceRepo,
                new FakeBatchBalanceRepository(BatchBalances),
                new FakeBatchRepository(Batches),
                new FakeStockValuationRepository(Valuations),
                new FakeCogsSnapshotRepository(Cogs));
        }
        public StockBalance Balance(Guid store) =>
            Balances.First(b => b.SkuId == SkuId && b.StoreId == store);
    }

    [Fact]
    public async Task AllocationDispatchReceipt_PartialThenFull_VarianceAndInTransit()
    {
        var w = new World();
        (await w.Posting.PostInAsync(SkuId, StoreA, "GRN", Guid.NewGuid(), null, 10m,
            null, null, null, default, TenantId, unitCost: 100m)).IsSuccess.Should().BeTrue();
        var alloc = StockAllocation.Create(SkuId, StoreA, StoreB, null, 10m, null).Value!;
        alloc.TenantId = TenantId; alloc.Approve();
        w.Balance(StoreA).Allocate(10m);
        w.Allocations.Add(alloc);
        var dispatch = new CompleteAllocationCommandHandler(
            new FakeStockAllocationRepository(w.Allocations), w.BalanceRepo, w.Posting,
            w.Uow, w.Outbox, w.Tenant);
        (await dispatch.Handle(new CompleteAllocationCommand(alloc.Id), default))
            .IsSuccess.Should().BeTrue();
        w.Balance(StoreB).InTransitQty.Should().Be(10m);
        w.Balance(StoreB).Available().Should().Be(0m);

        var confirm = new ConfirmAllocationReceiptCommandHandler(
            new FakeStockAllocationRepository(w.Allocations), w.Posting, w.Uow, w.Outbox, w.Tenant);
        var partial = await confirm.Handle(new ConfirmAllocationReceiptCommand(alloc.Id, 8m), default);
        partial.IsSuccess.Should().BeTrue(partial.Error?.Message);
        partial.Value!.Status.Should().Be(StockAllocation.PartiallyReceived);
        partial.Value.VarianceQty.Should().Be(2m);
        w.Balance(StoreB).PhysicalQty.Should().Be(8m);
        w.Balance(StoreB).InTransitQty.Should().Be(2m);
        // Over-receipt rejected.
        (await confirm.Handle(new ConfirmAllocationReceiptCommand(alloc.Id, 3m), default))
            .IsFailure.Should().BeTrue();
        var full = await confirm.Handle(new ConfirmAllocationReceiptCommand(alloc.Id, 2m), default);
        full.Value!.Status.Should().Be(StockAllocation.Received);
        w.Balance(StoreB).InTransitQty.Should().Be(0m);
        w.Balance(StoreB).PhysicalQty.Should().Be(10m);
    }

    [Fact]
    public async Task BatchBalances_FefoEarliestExpiry_ExpiredBlocked_RecallQuarantines()
    {
        var w = new World();
        var early = Batch.Create(SkuId, "EARLY", null,
            DateOnly.FromDateTime(DateTime.UtcNow).AddDays(5)).Value!;
        var late = Batch.Create(SkuId, "LATE", null,
            DateOnly.FromDateTime(DateTime.UtcNow).AddDays(90)).Value!;
        early.TenantId = TenantId; late.TenantId = TenantId;
        w.Batches.AddRange(new[] { early, late });
        await w.Posting.PostInAsync(SkuId, StoreA, "GRN", Guid.NewGuid(), null, 5m,
            null, late.Id, null, default, TenantId, unitCost: 10m);
        await w.Posting.PostInAsync(SkuId, StoreA, "GRN", Guid.NewGuid(), null, 5m,
            null, early.Id, null, default, TenantId, unitCost: 10m);
        w.BatchBalances.Should().HaveCount(2);

        var fefo = new GetFefoPickQueryHandler(
            new FakeBatchBalanceRepository(w.BatchBalances), new FakeBatchRepository(w.Batches));
        var pick = await fefo.Handle(new GetFefoPickQuery(SkuId, StoreA, 7m), default);
        pick.Value!.Lines[0].BatchCode.Should().Be("EARLY");
        pick.Value.Lines[0].Qty.Should().Be(5m);
        pick.Value.Lines[1].BatchCode.Should().Be("LATE");

        // Issue beyond batch balance fails (negative batch stock disallowed).
        (await w.Posting.PostOutAsync(SkuId, StoreA, "POS_SALE", Guid.NewGuid(), null, 6m,
            null, early.Id, null, default, TenantId)).IsFailure.Should().BeTrue();

        // Recall quarantines early batch everywhere; ATP drops by 5.
        var recall = new UpdateBatchStatusCommandHandler(new FakeBatchRepository(w.Batches),
            w.Uow, new FakeBatchBalanceRepository(w.BatchBalances), w.BalanceRepo);
        (await recall.Handle(new UpdateBatchStatusCommand(early.Id,
            new UpdateBatchStatusRequest(Batch.Recalled)), default)).IsSuccess.Should().BeTrue();
        w.BatchBalances.First(b => b.BatchId == early.Id).QuarantinedQty.Should().Be(5m);
        w.Balance(StoreA).Available().Should().Be(5m);
        // Recalled batch cannot be issued.
        (await w.Posting.PostOutAsync(SkuId, StoreA, "POS_SALE", Guid.NewGuid(), null, 1m,
            null, early.Id, null, default, TenantId)).IsFailure.Should().BeTrue();
        // Recall trace lists movements.
        var trace = new GetRecallTraceQueryHandler(new FakeBatchRepository(w.Batches),
            new FakeInventoryLedgerRepository(w.Ledger),
            new FakeBatchBalanceRepository(w.BatchBalances));
        var traced = await trace.Handle(new GetRecallTraceQuery(early.Id), default);
        traced.Value!.Movements.Should().NotBeEmpty();
    }

    [Fact]
    public async Task Valuation_WeightedAverage_CogsSnapshot_UnknownCostFlagged()
    {
        var w = new World();
        await w.Posting.PostInAsync(SkuId, StoreA, "GRN", Guid.NewGuid(), null, 10m,
            null, null, null, default, TenantId, unitCost: 100m);
        await w.Posting.PostInAsync(SkuId, StoreA, "GRN", Guid.NewGuid(), null, 10m,
            null, null, null, default, TenantId, unitCost: 200m);
        w.Valuations.Single().WeightedAverageCost.Should().Be(150m);
        await w.Posting.PostOutAsync(SkuId, StoreA, "POS_SALE", Guid.NewGuid(), null, 4m,
            null, null, null, default, TenantId);
        w.Cogs.Single().Amount.Should().Be(600m);
        w.Cogs.Single().CostKnown.Should().BeTrue();
        w.Valuations.Single().QtyOnHand.Should().Be(16m);
        w.Valuations.Single().TotalValue.Should().Be(2400m);
    }

    [Fact]
    public void Reservation_PartialRelease_AndTtlPolicy()
    {
        var r = StockReservation.Create(SkuId, StoreA, StockReservation.B2B,
            Guid.NewGuid(), 10m, DateTimeOffset.UtcNow.AddDays(3)).Value!;
        r.ReleasePartial(4m).IsSuccess.Should().BeTrue();
        r.RemainingQty.Should().Be(6m);
        r.Status.Should().Be(StockReservation.Active);
        r.ReleasePartial(6m).IsSuccess.Should().BeTrue();
        r.Status.Should().Be(StockReservation.Released);
        StockReservation.DefaultTtl(StockReservation.Pos).Should().Be(TimeSpan.FromMinutes(30));
        StockReservation.DefaultTtl(StockReservation.B2B).Should().Be(TimeSpan.FromHours(72));
    }

    [Fact]
    public void Adjustment_SoD_AndHighTier()
    {
        var creator = Guid.NewGuid();
        var adj = StockAdjustment.Create(SkuId, StoreA, -150m, "DAMAGE").Value!;
        adj.CreatedBy = creator;
        adj.SubmitForApproval();
        adj.Approve(creator, hasHighTierApproval: true).IsFailure.Should().BeTrue();
        adj.Approve(Guid.NewGuid(), hasHighTierApproval: false).IsFailure.Should().BeTrue();
        adj.Approve(Guid.NewGuid(), hasHighTierApproval: true).IsSuccess.Should().BeTrue();
    }

    [Fact]
    public void AllocationPolicy_ScarceStock_PriorityAndSafety()
    {
        var policies = new[]
        {
            AllocationPolicy.Create("POS", null, 1, 2m, false).Value!,
            AllocationPolicy.Create("OMS", null, 2, 0m, false).Value!,
        };
        var grants = AllocationPolicyEngine.Evaluate(10m, policies, new[]
        {
            new AllocationPolicyEngine.Demand("OMS", 8m),
            new AllocationPolicyEngine.Demand("POS", 8m),
        });
        grants[0].Channel.Should().Be("POS");
        grants[0].GrantedQty.Should().Be(8m); // safety floor 2 withheld from itself? 10-2=8
        grants[1].GrantedQty.Should().Be(2m);
        grants[1].ShortQty.Should().Be(6m);
    }

    [Fact]
    public void CycleCountLine_Tolerance_AndRecount()
    {
        var line = CycleCountLine.Create(Guid.NewGuid(), SkuId, 100m, 90m).Value!;
        line.IsOutOfTolerance.Should().BeTrue();
        line.Recount(99m).IsSuccess.Should().BeTrue();
        line.IsOutOfTolerance.Should().BeFalse();
        line.RecountCount.Should().Be(1);
    }
}
