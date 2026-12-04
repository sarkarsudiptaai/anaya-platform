using Anaya.Inventory.Application.Consumers;
using Anaya.Inventory.Application.Repositories;
using Anaya.Inventory.Application.Services;
using Anaya.Inventory.Domain;
using Anaya.Inventory.Infrastructure;
using Anaya.Inventory.Infrastructure.Repositories;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Anaya.Inventory.Tests;

/// <summary>
/// Database-gated tests (skipped unless INVENTORY_TEST_CONNECTION is set).
/// These prove what the in-memory handler tests cannot: the real EF
/// repositories round-trip through PostgreSQL, the database-generated
/// <c>available_qty</c> / <c>variance_qty</c> columns compute (in memory
/// they stay 0), and the real <c>EfInboxStore</c> records each consumer
/// event exactly once — the second recording returns false and the
/// redelivery is a no-op.
///
/// The schema is sql/06_inventory.sql (11 tables, schema "inventory"),
/// run by Babi — never by EF migrations. These tests assume it is already
/// applied to the database INVENTORY_TEST_CONNECTION points at.
/// </summary>
public sealed class InventoryDbTests : IClassFixture<TestFixture>
{
    private readonly TestFixture _fixture;

    public InventoryDbTests(TestFixture fixture)
    {
        _fixture = fixture;
    }

    [RequiresPostgres]
    public async Task StockReceipt_WritesLedgerRow_AndBalance_ThroughRealRepositories()
    {
        var skuId = Guid.NewGuid();
        var storeId = Guid.NewGuid();
        var grnId = Guid.NewGuid();

        using (var db = _fixture.CreateDbContext())
        {
            var posting = Posting(db);
            var row = await posting.PostInAsync(skuId, storeId, "GRN", grnId, "GRN-1001",
                10m, null, null, null, CancellationToken.None);
            row.IsSuccess.Should().BeTrue();
            await db.SaveChangesAsync();
        }

        // A fresh context re-reads from the database: the balance row exists
        // and the generated available_qty column computed.
        using (var db = _fixture.CreateDbContext())
        {
            var ledgerRow = await db.InventoryLedger.FirstOrDefaultAsync(
                l => l.DocumentId == grnId);
            ledgerRow.Should().NotBeNull();
            ledgerRow!.MovementType.Should().Be(InventoryLedger.In);
            ledgerRow.Qty.Should().Be(10m);

            var balance = await db.StockBalances.FirstOrDefaultAsync(
                b => b.SkuId == skuId && b.StoreId == storeId);
            balance.Should().NotBeNull();
            balance!.PhysicalQty.Should().Be(10m);
            balance.AvailableQty.Should().Be(10m); // GENERATED ALWAYS column
            balance.Available().Should().Be(10m);
        }
    }

    [RequiresPostgres]
    public async Task AvailableToPromise_ThroughRealRepositories_WorkedExample()
    {
        var skuId = Guid.NewGuid();
        var storeId = Guid.NewGuid();

        using (var db = _fixture.CreateDbContext())
        {
            var posting = Posting(db);
            var seeded = await posting.PostInAsync(skuId, storeId, "SEED", Guid.NewGuid(), null,
                28m, null, null, null, CancellationToken.None);
            seeded.IsSuccess.Should().BeTrue();
            await db.SaveChangesAsync();

            var balance = await db.StockBalances.FirstAsync(
                b => b.SkuId == skuId && b.StoreId == storeId);
            balance.Reserve(5m).IsSuccess.Should().BeTrue();
            balance.Allocate(3m).IsSuccess.Should().BeTrue();
            balance.Quarantine(2m).IsSuccess.Should().BeTrue();
            await db.SaveChangesAsync();
        }

        using (var db = _fixture.CreateDbContext())
        {
            var balance = await db.StockBalances.FirstAsync(
                b => b.SkuId == skuId && b.StoreId == storeId);
            balance.PhysicalQty.Should().Be(28m);
            balance.ReservedQty.Should().Be(5m);
            balance.AllocatedQty.Should().Be(3m);
            balance.QuarantinedQty.Should().Be(2m);
            balance.Available().Should().Be(18m);
            balance.AvailableQty.Should().Be(18m); // GENERATED ALWAYS column, not the formula
        }
    }

    [RequiresPostgres]
    public async Task ProcurementGoodsReceived_RecordedExactlyOnce_InInbox()
    {
        var storeId = Guid.NewGuid();
        var skuA = Guid.NewGuid();
        var skuB = Guid.NewGuid();
        var grnId = Guid.NewGuid();
        var evt = new ProcurementGoodsReceived(_fixture.TenantId, grnId, "GRN-1001",
            Guid.NewGuid(), storeId,
            new[]
            {
                new ProcurementGoodsReceivedLineItem(skuA, Guid.NewGuid(), 10m, null),
                new ProcurementGoodsReceivedLineItem(skuB, Guid.NewGuid(), 5m, null),
            },
            DateTimeOffset.UtcNow);

        using (var db = _fixture.CreateDbContext())
        {
            var handler = new ProcurementGoodsReceivedHandler(
                new EfInboxStore(db), Posting(db), db, new OutboxWriter(db, new FixedTenantProvider(_fixture.TenantId)));

            var first = await handler.HandleAsync(evt);
            first.IsSuccess.Should().BeTrue();
            var second = await handler.HandleAsync(evt);
            second.IsSuccess.Should().BeTrue(); // redelivery: no-op, not an error
        }

        using (var db = _fixture.CreateDbContext())
        {
            var inbox = await db.InboxEvents
                .Where(e => e.EventId == $"ProcurementGoodsReceived:{grnId}")
                .ToListAsync();
            inbox.Should().ContainSingle();
            inbox[0].Status.Should().Be("PROCESSED");
            inbox[0].TenantId.Should().Be(_fixture.TenantId);

            var ledgerRows = await db.InventoryLedger
                .Where(l => l.DocumentId == grnId)
                .ToListAsync();
            ledgerRows.Should().HaveCount(2);
            ledgerRows.Should().OnlyContain(l => l.MovementType == InventoryLedger.In);

            var outbox = await db.OutboxEvents
                .Where(e => e.EventType == nameof(InventoryStockReceived))
                .ToListAsync();
            outbox.Should().HaveCount(2);
            outbox.Should().OnlyContain(e => e.Status == "PENDING");

            var balanceA = await db.StockBalances.FirstAsync(b => b.SkuId == skuA);
            balanceA.PhysicalQty.Should().Be(10m);
            var balanceB = await db.StockBalances.FirstAsync(b => b.SkuId == skuB);
            balanceB.PhysicalQty.Should().Be(5m);
        }
    }

    [RequiresPostgres]
    public async Task ProductionReceiptPosted_RecordedExactlyOnce_InInbox()
    {
        var storeId = Guid.NewGuid();
        var fgSkuId = Guid.NewGuid();
        var receiptId = Guid.NewGuid();
        var woId = Guid.NewGuid();
        var evt = new ProductionReceiptPosted(_fixture.TenantId, receiptId, woId,
            storeId, fgSkuId, 5m, null, DateTimeOffset.UtcNow);

        using (var db = _fixture.CreateDbContext())
        {
            var handler = new ProductionReceiptPostedHandler(
                new EfInboxStore(db), Posting(db), db, new OutboxWriter(db, new FixedTenantProvider(_fixture.TenantId)));

            var first = await handler.HandleAsync(evt);
            first.IsSuccess.Should().BeTrue();
            var second = await handler.HandleAsync(evt);
            second.IsSuccess.Should().BeTrue();
        }

        using (var db = _fixture.CreateDbContext())
        {
            var inbox = await db.InboxEvents
                .Where(e => e.EventId == $"ProductionReceiptPosted:{receiptId}")
                .ToListAsync();
            inbox.Should().ContainSingle();
            inbox[0].Status.Should().Be("PROCESSED");

            var ledgerRow = await db.InventoryLedger.FirstOrDefaultAsync(
                l => l.DocumentId == woId);
            ledgerRow.Should().NotBeNull();
            ledgerRow!.MovementType.Should().Be(InventoryLedger.In);
            ledgerRow.Qty.Should().Be(5m);

            var balance = await db.StockBalances.FirstAsync(b => b.SkuId == fgSkuId);
            balance.PhysicalQty.Should().Be(5m);
        }
    }

    [RequiresPostgres]
    public async Task ProductionRawMaterialIssued_RecordedExactlyOnce_InInbox_NoOutboxEvent()
    {
        var storeId = Guid.NewGuid();
        var rawSkuId = Guid.NewGuid();
        var issueId = Guid.NewGuid();
        var woId = Guid.NewGuid();
        var evt = new ProductionRawMaterialIssued(_fixture.TenantId, issueId, woId,
            storeId, rawSkuId, 4m, DateTimeOffset.UtcNow);

        using (var db = _fixture.CreateDbContext())
        {
            // Seed raw stock first — the issue decrements what the GRN put in.
            var posting = Posting(db);
            var seeded = await posting.PostInAsync(rawSkuId, storeId, "GRN", Guid.NewGuid(),
                "GRN-1001", 10m, null, null, null, CancellationToken.None);
            seeded.IsSuccess.Should().BeTrue();
            await db.SaveChangesAsync();

            var handler = new ProductionRawMaterialIssuedHandler(
                new EfInboxStore(db), posting, db);

            var first = await handler.HandleAsync(evt);
            first.IsSuccess.Should().BeTrue();
            var second = await handler.HandleAsync(evt);
            second.IsSuccess.Should().BeTrue();
        }

        using (var db = _fixture.CreateDbContext())
        {
            var inbox = await db.InboxEvents
                .Where(e => e.EventId == $"ProductionRawMaterialIssued:{issueId}")
                .ToListAsync();
            inbox.Should().ContainSingle();
            inbox[0].Status.Should().Be("PROCESSED");

            var outRows = await db.InventoryLedger
                .Where(l => l.DocumentId == woId && l.MovementType == InventoryLedger.Out)
                .ToListAsync();
            outRows.Should().ContainSingle(); // issued once, not twice
            outRows[0].Qty.Should().Be(4m);

            var balance = await db.StockBalances.FirstAsync(b => b.SkuId == rawSkuId);
            balance.PhysicalQty.Should().Be(6m);

            // The issue mirrors Production's own event — no re-emit.
            var outbox = await db.OutboxEvents.ToListAsync();
            outbox.Should().BeEmpty();
        }
    }

    [RequiresPostgres]
    public async Task Consumer_TenantComesFromEvent_NotFromAmbientProvider()
    {
        var eventTenant = Guid.NewGuid();
        var storeId = Guid.NewGuid();
        var skuId = Guid.NewGuid();
        var grnId = Guid.NewGuid();
        var evt = new ProcurementGoodsReceived(eventTenant, grnId, "GRN-1001",
            Guid.NewGuid(), storeId,
            new[] { new ProcurementGoodsReceivedLineItem(skuId, Guid.NewGuid(), 7m, null) },
            DateTimeOffset.UtcNow);

        using (var db = _fixture.CreateDbContext())
        {
            var handler = new ProcurementGoodsReceivedHandler(
                new EfInboxStore(db), Posting(db), db, new OutboxWriter(db, new FixedTenantProvider(_fixture.TenantId)));
            var result = await handler.HandleAsync(evt);
            result.IsSuccess.Should().BeTrue();
        }

        using (var db = _fixture.CreateDbContext())
        {
            // The fixture tenant's filtered view must NOT see the other
            // tenant's rows; the unfiltered view must find them stamped
            // with the event tenant.
            var filtered = await db.StockBalances.FirstOrDefaultAsync(b => b.SkuId == skuId);
            filtered.Should().BeNull();

            var balance = await db.StockBalances.IgnoreQueryFilters()
                .FirstAsync(b => b.SkuId == skuId);
            balance.TenantId.Should().Be(eventTenant);
            balance.PhysicalQty.Should().Be(7m);

            var ledgerRow = await db.InventoryLedger.IgnoreQueryFilters()
                .FirstAsync(l => l.DocumentId == grnId);
            ledgerRow.TenantId.Should().Be(eventTenant);

            var inbox = await db.InboxEvents.IgnoreQueryFilters()
                .FirstAsync(e => e.EventId == $"ProcurementGoodsReceived:{grnId}");
            inbox.TenantId.Should().Be(eventTenant);
            inbox.Status.Should().Be("PROCESSED");
        }
    }

    // -- helpers ---------------------------------------------------------

    private static StockPostingService Posting(InventoryDbContext db) =>
        new(new InventoryLedgerRepository(db), new StockBalanceRepository(db));
}
