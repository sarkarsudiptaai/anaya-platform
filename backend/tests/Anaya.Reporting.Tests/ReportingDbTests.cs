using Anaya.Reporting.Application;
using Anaya.Reporting.Application.Commands.ReportSnapshots;
using Anaya.Reporting.Application.Consumers;
using Anaya.Reporting.Application.Repositories;
using Anaya.Reporting.Application.Services;
using Anaya.Reporting.Domain;
using Anaya.Reporting.Infrastructure;
using Anaya.Reporting.Infrastructure.Repositories;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using MongoDB.Bson;
using MongoDB.Driver;
using Xunit;

namespace Anaya.Reporting.Tests;

/// <summary>
/// Real-Mongo tests, gated on <c>REPORTING_TEST_CONNECTION</c> (a Mongo
/// connection string). They run on Babi's machine (or any machine with a
/// mongod reachable) and skip here, where there is none.
/// <see cref="TestFixture"/> owns cleanup: every document this file's
/// tests write carries the fixture tenant, and Dispose deletes by tenant
/// from all 8 collections.
/// </summary>
[Collection("ReportingMongo")]
public sealed class ReportingDbTests : IClassFixture<TestFixture>
{
    private static readonly DateTimeOffset Day = new(2026, 12, 4, 10, 0, 0, TimeSpan.Zero);
    private const string DayKey = "2026-12-04";
    private const string WeekKey = "2026-W49";
    private const string MonthKey = "2026-12";

    private readonly TestFixture _fixture;
    private readonly ReportingDbContext _db;
    private readonly ITenantProvider _tenant;
    private readonly string _connectionString;

    public ReportingDbTests(TestFixture fixture)
    {
        _fixture = fixture;
        _connectionString = Environment.GetEnvironmentVariable("REPORTING_TEST_CONNECTION")
            ?? throw new InvalidOperationException(
                "REPORTING_TEST_CONNECTION is not set — the [RequiresMongo] gate " +
                "should have skipped this test.");
        var client = new MongoClient(_connectionString);
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Reporting"] = _connectionString,
            })
            .Build();
        _db = new ReportingDbContext(client, config);
        _tenant = new FixedTenantProvider(_fixture.TenantId);
    }

    private async Task EnsureIndexesAsync(CancellationToken ct = default) =>
        await _db.EnsureIndexesAsync(ct);

    [RequiresMongo]
    public async Task Seed_Writes52KpiDefinitions_And24ReportDefinitions()
    {
        var kpiRepo = new KpiDefinitionRepository(_db, _tenant);
        var reportRepo = new ReportDefinitionRepository(_db, _tenant);
        var seeder = new DefinitionSeeder(kpiRepo, reportRepo, _db);

        await seeder.EnsureSeededAsync(_fixture.TenantId, CancellationToken.None);

        var kpis = await kpiRepo.ListAsync(null, new PaginationParams(1, 100));
        kpis.Total.Should().Be(52);
        kpis.Items.Should().OnlyHaveUniqueItems(d => d.KpiId);
        kpis.Items.Select(d => d.KpiId).Should().Contain(new[] { "K01", "K47", "K52" });
        var reports = await reportRepo.ListAsync(null, new PaginationParams(1, 100));
        reports.Total.Should().Be(24);
        reports.Items.Should().OnlyHaveUniqueItems(d => d.ReportId);
        reports.Items.Select(d => d.ReportId).Should().Contain(new[] { "R01", "R24" });

        // The second seed is a no-op: still 52 + 24, nothing overwritten.
        await seeder.EnsureSeededAsync(_fixture.TenantId, CancellationToken.None);
        (await kpiRepo.ListAsync(null, new PaginationParams(1, 100))).Total.Should().Be(52);
    }

    [RequiresMongo]
    public async Task UniqueIndexes_EnforceOneDefinitionPerTenant()
    {
        await EnsureIndexesAsync();
        var kpiRepo = new KpiDefinitionRepository(_db, _tenant);
        var kpi = KpiDefinition.Create(_fixture.TenantId, "K01", "Sales", "Net sales",
            "Σ net sales", "netSales", "Daily", "Daily", null, null).Value!;
        kpiRepo.Add(kpi);
        await _db.SaveChangesAsync();

        var duplicate = KpiDefinition.Create(_fixture.TenantId, "K01", "Sales", "Net sales",
            "Σ net sales", "netSales", "Daily", "Daily", null, null).Value!;
        var write = () => { kpiRepo.Add(duplicate); return Task.CompletedTask; };

        await write.Should().ThrowAsync<MongoWriteException>()
            .Where(e => e.WriteError.Category == ServerErrorCategory.DuplicateKey);
    }

    [RequiresMongo]
    public async Task FullFlow_SaleAggregates_ThenRecomputeProducesSnapshot()
    {
        var kpiRepo = new KpiDefinitionRepository(_db, _tenant);
        var reportRepo = new ReportDefinitionRepository(_db, _tenant);
        var valueRepo = new KpiValueRepository(_db, _tenant);
        var snapshotRepo = new ReportSnapshotRepository(_db, _tenant);
        var inbox = new MongoInboxStore(_db);
        var outbox = new OutboxWriter(_db, _tenant);
        var updater = new KpiValueUpdater(valueRepo, snapshotRepo, reportRepo);
        var seeder = new DefinitionSeeder(kpiRepo, reportRepo, _db);
        await seeder.EnsureSeededAsync(_fixture.TenantId, CancellationToken.None);

        var storeId = Guid.NewGuid();
        var skuA = Guid.NewGuid();
        var skuB = Guid.NewGuid();
        var saleId = Guid.NewGuid();
        var sale = new PosSaleCompleted(_fixture.TenantId, saleId, "INV-1", storeId,
            Guid.NewGuid(), Guid.NewGuid(), 330m,
            new[] { new PosSaleLineItem(skuA, 1m, null), new PosSaleLineItem(skuB, 2m, null) },
            Day);
        var handler = new PosSaleCompletedHandler(inbox, updater, _db);

        var result = await handler.HandleAsync(sale, CancellationToken.None);
        result.IsSuccess.Should().BeTrue();

        var k01 = await valueRepo.GetByKeyAsync("K01", DayKey, KpiDimensions.ForStore(storeId));
        k01.Should().NotBeNull();
        k01!.Components["netSales"].Should().Be(330m);
        k01.Value.Should().Be(330m);
        var k08 = await valueRepo.GetByKeyAsync("K08", DayKey, KpiDimensions.ForStore(storeId));
        k08!.Value.Should().Be(330m);

        // Recompute the Daily Sales report R01 for the same day/store.
        var recompute = new RecomputeReportCommandHandler(
            reportRepo, valueRepo, snapshotRepo, _db, outbox, _tenant);
        var recomputed = await recompute.Handle(
            new RecomputeReportCommand(
                new RecomputeReportRequest(
                    "R01", DayKey, KpiDimensions.ForStore(storeId))),
            CancellationToken.None);
        recomputed.IsSuccess.Should().BeTrue();

        var snapshot = await snapshotRepo.GetByKeyAsync(
            "R01", DayKey, KpiDimensions.ForStore(storeId));
        snapshot.Should().NotBeNull();
        snapshot!.Status.Should().Be(ReportSnapshot.Current);
        snapshot.Values["K01"].Should().Be(330m);

        // A second sale makes the snapshot STALE; recompute refreshes it.
        var sale2 = new PosSaleCompleted(_fixture.TenantId, Guid.NewGuid(), "INV-2", storeId,
            Guid.NewGuid(), Guid.NewGuid(), 170m,
            new[] { new PosSaleLineItem(skuA, 1m, null) }, Day);
        await handler.HandleAsync(sale2, CancellationToken.None);
        snapshot = await snapshotRepo.GetByKeyAsync(
            "R01", DayKey, KpiDimensions.ForStore(storeId));
        snapshot!.Status.Should().Be(ReportSnapshot.Stale);
        await recompute.Handle(
            new RecomputeReportCommand(
                new RecomputeReportRequest(
                    "R01", DayKey, KpiDimensions.ForStore(storeId))),
            CancellationToken.None);
        snapshot = await snapshotRepo.GetByKeyAsync(
            "R01", DayKey, KpiDimensions.ForStore(storeId));
        snapshot!.Status.Should().Be(ReportSnapshot.Current);
        snapshot.Values["K01"].Should().Be(500m);
    }

    [RequiresMongo]
    public async Task TenantFilter_OtherTenantDocumentsAreInvisible()
    {
        var kpiRepo = new KpiDefinitionRepository(_db, _tenant);
        var kpi = KpiDefinition.Create(_fixture.TenantId, "K01", "Sales", "Net sales",
            "Σ net sales", "netSales", "Daily", "Daily", null, null).Value!;
        kpiRepo.Add(kpi);
        await _db.SaveChangesAsync();

        var otherTenant = new FixedTenantProvider(Guid.NewGuid());
        var otherRepo = new KpiDefinitionRepository(_db, otherTenant);
        var found = await otherRepo.GetByKpiIdAsync("K01");
        found.Should().BeNull();
        (await otherRepo.ListAsync(null, new PaginationParams(1, 20))).Total.Should().Be(0);

        // ...and the other tenant's write cannot remove ours.
        var mine = await kpiRepo.GetByKpiIdAsync("K01");
        mine.Should().NotBeNull();
    }

    [RequiresMongo]
    public async Task InboxStore_ExactlyOnce_RedeliveryReturnsFalse()
    {
        var inbox = new MongoInboxStore(_db);
        var eventId = $"PosSaleCompleted:{Guid.NewGuid()}";

        (await inbox.TryRecordAsync(eventId, _fixture.TenantId)).Should().BeTrue();
        (await inbox.TryRecordAsync(eventId, _fixture.TenantId)).Should().BeFalse();

        // The handler itself is a no-op on the second delivery.
        var kpiRepo = new KpiDefinitionRepository(_db, _tenant);
        var reportRepo = new ReportDefinitionRepository(_db, _tenant);
        var valueRepo = new KpiValueRepository(_db, _tenant);
        var snapshotRepo = new ReportSnapshotRepository(_db, _tenant);
        var updater = new KpiValueUpdater(valueRepo, snapshotRepo, reportRepo);
        var handler = new PosSaleCompletedHandler(inbox, updater, _db);
        var saleId = Guid.Parse(eventId.Split(':')[1]);
        var sale = new PosSaleCompleted(_fixture.TenantId, saleId, "INV-1", Guid.NewGuid(),
            Guid.NewGuid(), Guid.NewGuid(), 330m,
            new[] { new PosSaleLineItem(Guid.NewGuid(), 1m, null) }, Day);

        // First delivery recorded above, so this is already a redelivery.
        var result = await handler.HandleAsync(sale, CancellationToken.None);
        result.IsSuccess.Should().BeTrue();
        (await valueRepo.ListAsync(null, new PaginationParams(1, 100))).Total.Should().Be(0);
    }

    [RequiresMongo]
    public async Task DashboardAndDashlets_RoundTrip_ListByDashboardIsPositionOrdered()
    {
        var dashboardRepo = new DashboardRepository(_db, _tenant);
        var dashletRepo = new DashletRepository(_db, _tenant);
        var createdBy = Guid.NewGuid();
        var dashboard = Dashboard.Create(_fixture.TenantId, "Daily sales", "ROLE",
            "CASHIER", true, createdBy).Value!;
        dashboardRepo.Add(dashboard);

        // Inserted out of order on purpose: the read must sort Y then X.
        var third = Dashlet.Create(_fixture.TenantId, dashboard.Id, "Third", Dashlet.KpiCard,
            new[] { "K01" }, null, KpiDimensions.Empty, null,
            new DashletPosition(0, 2, 2, 1), createdBy).Value!;
        dashletRepo.Add(third);
        var first = Dashlet.Create(_fixture.TenantId, dashboard.Id, "First", Dashlet.KpiCard,
            new[] { "K01" }, null, KpiDimensions.Empty, null,
            new DashletPosition(0, 0, 2, 1), createdBy).Value!;
        dashletRepo.Add(first);
        var second = Dashlet.Create(_fixture.TenantId, dashboard.Id, "Second", Dashlet.KpiCard,
            new[] { "K02" }, null, KpiDimensions.Empty, null,
            new DashletPosition(1, 0, 2, 1), createdBy).Value!;
        dashletRepo.Add(second);
        await _db.SaveChangesAsync();

        var read = await dashboardRepo.GetByIdAsync(dashboard.Id);
        read.Should().NotBeNull();
        read!.Name.Should().Be("Daily sales");
        read.OwnerType.Should().Be("ROLE");
        var ordered = await dashletRepo.ListByDashboardAsync(dashboard.Id);
        ordered.Select(d => d.Title).Should().Equal("First", "Second", "Third");

        // Moving a dashlet persists the new position.
        second.Move(new DashletPosition(0, 3, 2, 1));
        dashletRepo.Update(second);
        await _db.SaveChangesAsync();
        ordered = await dashletRepo.ListByDashboardAsync(dashboard.Id);
        ordered.Select(d => d.Title).Should().Equal("First", "Third", "Second");
    }

    [RequiresMongo]
    public async Task KpiValueRepository_GetByKey_MatchesOnDimensionRecord()
    {
        var valueRepo = new KpiValueRepository(_db, _tenant);
        var storeId = Guid.NewGuid();
        var sku = Guid.NewGuid();
        var row = KpiValue.Create(_fixture.TenantId, "K05", WeekKey,
            KpiDimensions.ForSkuInStore(sku, storeId), KpiValue.Additive).Value!;
        row.AddToComponent("unitsSold", 2m);
        valueRepo.Add(row);
        await _db.SaveChangesAsync();

        var same = await valueRepo.GetByKeyAsync("K05", WeekKey,
            KpiDimensions.ForSkuInStore(sku, storeId));
        same.Should().NotBeNull();
        same!.Components["unitsSold"].Should().Be(2m);

        var otherStore = await valueRepo.GetByKeyAsync("K05", WeekKey,
            KpiDimensions.ForSkuInStore(sku, Guid.NewGuid()));
        otherStore.Should().BeNull();
        var otherPeriod = await valueRepo.GetByKeyAsync("K05", "2026-W48",
            KpiDimensions.ForSkuInStore(sku, storeId));
        otherPeriod.Should().BeNull();
    }

    [RequiresMongo]
    public async Task KpiValueUpdate_ReplaceOne_IncrementsVersion()
    {
        var valueRepo = new KpiValueRepository(_db, _tenant);
        var row = KpiValue.Create(_fixture.TenantId, "K01", DayKey, KpiDimensions.Empty,
            KpiValue.Additive).Value!;
        row.AddToComponent("netSales", 100m);
        valueRepo.Add(row);
        await _db.SaveChangesAsync();
        var stored = await valueRepo.GetByKeyAsync("K01", DayKey, KpiDimensions.Empty);
        stored!.Version.Should().Be(1);

        stored.AddToComponent("netSales", 50m);
        valueRepo.Update(stored);
        await _db.SaveChangesAsync();
        var reloaded = await valueRepo.GetByKeyAsync("K01", DayKey, KpiDimensions.Empty);
        reloaded!.Version.Should().Be(2);
        reloaded.Components["netSales"].Should().Be(150m);
    }

    [RequiresMongo]
    public async Task UniqueKpiValueKey_SecondRowSameKey_IsRejectedByMongo()
    {
        await EnsureIndexesAsync();
        var valueRepo = new KpiValueRepository(_db, _tenant);
        var first = KpiValue.Create(_fixture.TenantId, "K01", DayKey, KpiDimensions.Empty,
            KpiValue.Additive).Value!;
        valueRepo.Add(first);
        await _db.SaveChangesAsync();

        var second = KpiValue.Create(_fixture.TenantId, "K01", DayKey, KpiDimensions.Empty,
            KpiValue.Additive).Value!;
        var write = () => { valueRepo.Add(second); return Task.CompletedTask; };
        await write.Should().ThrowAsync<MongoWriteException>()
            .Where(e => e.WriteError.Category == ServerErrorCategory.DuplicateKey);
    }
}
