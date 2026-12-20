using Anaya.Procurement.Application.Consumers;
using Anaya.Procurement.Application.Repositories;
using Anaya.Procurement.Domain;
using Anaya.Shared.Contracts;
using FluentAssertions;
using Xunit;

namespace Anaya.Procurement.Tests;

/// <summary>Slice 7 S-E6.3: offline RECEIVE_DRAFT becomes a DRAFT GRN
/// (QC/post stay human); over-receipt scan guard fails the document.</summary>
public sealed class Slice7HandheldTests
{
    private static readonly Guid TenantId = Guid.NewGuid();
    private static readonly Guid StoreId = Guid.NewGuid();
    private static readonly Guid SkuId = Guid.NewGuid();

    private sealed class FakeInbox : IInboxStore
    {
        private readonly HashSet<string> _seen = new();
        public Task<bool> TryRecordAsync(string eventId, Guid tenantId,
            CancellationToken ct = default) =>
            Task.FromResult(_seen.Add(eventId));
    }

    private sealed class World
    {
        public List<PurchaseOrder> Orders { get; } = new();
        public List<PurchaseOrderLine> PoLines { get; } = new();
        public List<GoodsReceipt> Receipts { get; } = new();
        public List<GoodsReceiptLine> ReceiptLines { get; } = new();
        public PurchaseOrder Order { get; }

        public World(decimal ordered)
        {
            Order = PurchaseOrder.Create("PO-HH-1", Guid.NewGuid(), StoreId,
                DateOnly.FromDateTime(DateTime.UtcNow), null, null).Value!;
            Order.TenantId = TenantId;
            Order.Approve(Guid.NewGuid());
            Order.Submit();
            Orders.Add(Order);
            var line = PurchaseOrderLine.Create(Order.Id, SkuId, null,
                ordered, 10m).Value!;
            line.TenantId = TenantId;
            PoLines.Add(line);
        }

        public PosOfflineDocumentIngestedHandler Handler() => new(
            new FakeInbox(),
            new FakePurchaseOrderRepository(Orders),
            new FakePurchaseOrderLineRepository(PoLines),
            new FakeGoodsReceiptRepository(Receipts),
            new FakeGoodsReceiptLineRepository(ReceiptLines),
            new FakeUnitOfWork());

        public PosOfflineDocumentIngested Event(decimal scanned) => new(
            TenantId, Guid.NewGuid(), Guid.NewGuid(), StoreId,
            "RECEIVE_DRAFT", Guid.NewGuid(), 1, 0m, Order.Id.ToString(),
            DateTimeOffset.UtcNow,
            new[] { new PosOfflineDocumentLineItem(SkuId, scanned) },
            Guid.NewGuid());
    }

    [Fact]
    public async Task ReceiveDraft_CreatesDraftGrn_StockNotMoved()
    {
        var world = new World(ordered: 10m);
        var result = await world.Handler().HandleAsync(world.Event(6m));
        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        world.Receipts.Should().HaveCount(1);
        world.Receipts[0].Status.Should().Be(GoodsReceipt.Draft);
        world.ReceiptLines.Should().HaveCount(1);
    }

    [Fact]
    public async Task ReceiveDraft_OverReceipt_FailsNothingCreated()
    {
        var world = new World(ordered: 5m);
        var result = await world.Handler().HandleAsync(world.Event(6m));
        result.IsFailure.Should().BeTrue();
        world.Receipts.Should().BeEmpty();
    }
}
