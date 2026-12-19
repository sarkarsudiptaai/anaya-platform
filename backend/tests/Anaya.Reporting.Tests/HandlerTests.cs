using System.Linq.Expressions;
using Anaya.Reporting.Application;
using Anaya.Reporting.Application.Commands.Dashboards;
using Anaya.Reporting.Application.Commands.Dashlets;
using Anaya.Reporting.Application.Commands.ReportSnapshots;
using Anaya.Reporting.Application.Consumers;
using Anaya.Reporting.Application.Queries.Dashboards;
using Anaya.Reporting.Application.Queries.Definitions;
using Anaya.Reporting.Application.Queries.KpiValues;
using Anaya.Reporting.Application.Queries.ReportSnapshots;
using Anaya.Reporting.Application.Repositories;
using Anaya.Reporting.Application.Services;
using Anaya.Reporting.Domain;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentAssertions;
using Xunit;

namespace Anaya.Reporting.Tests;

/// <summary>
/// Handler tests for the Reporting service, against hand-written in-memory
/// fake repositories — no Moq, no database. The ValidationBehavior pipeline
/// is NOT exercised here (see ValidatorTests); these tests prove handler
/// logic: the dashboard/dashlet lifecycle and ownership rules, the
/// recompute (a snapshot never aggregates across dimension levels), the
/// definition seed (52 KPI + 24 report definitions, once, never
/// overwriting), the KpiValueUpdater (ADDITIVE sums, SNAPSHOT/RECORDED
/// replaces, distinct-count SeenKeys, CURRENT snapshots going STALE on
/// overlapping input changes), and all 12 consumers (18 events) — sale
/// → K01/K02/K04/K05/K08/K09/K47 components, void → negative deltas,
/// forecast evaluated → K47 recorded as stated, no cross-service reads
/// (the only read a consumer does is this service's own K09 history for
/// K13's trailing average).
///
/// VERIFIED handler surface (read from Anaya.Reporting.Application on
/// 2026-12-04):
///   Commands (8): Create/Update/DeleteDashboard, Add/Update/Remove/
///     ReorderDashlet, RecomputeReport.
///   Queries (11): Get/List dashboards (+ GetDashboardWithDashlets),
///     Get/List KPI definitions, Get/List report definitions, Get/List KPI
///     values, Get/List report snapshots.
///   Consumers (12 handler classes, 18 events): PosSaleCompleted,
///     PosSaleVoided, PosDaySessionClosed, InventoryStockReceived,
///     InventoryStockAdjusted, Returns (ReturnReceived, ReturnRefunded),
///     Orders (OrderConfirmed, OrderFulfilmentDispatched, OrderDelivered),
///     GoodsReceived (ProcurementGoodsReceived), InvoiceMatch
///     (ProcurementInvoiceMatched, ProcurementInvoiceMismatch), Loyalty
///     (LoyaltyPointsEarned/Redeemed/Adjusted), ForecastEvaluated,
///     JournalEntryPosted.
///   Outbox events (3, Shared.Contracts): ReportSnapshotComputed,
///     DashboardCreated, DashletAdded. Consumers emit NO outbox events —
///     they write kpi_values only.
///   No idempotency keys anywhere in this service: no create carries one,
///     so there is no replay path and no IsReplay fact. Duplicates are
///     409s where a unique index exists (definitions, value keys,
///     snapshot keys) — enforced by Mongo, not by the handlers.
///   One Mongo difference from the EF services, handled by the fakes (see
///     <see cref="InMemoryRepository{T}"/>): there is no change tracker,
///     so Add/Update/Remove write immediately — the fake inserts and
///     replaces at once instead of staging until SaveChanges (the
///     Planning fake's staging would break LoyaltyPointsHandler, which
///     creates the K43 row in EnsureSeenAsync and then adds to it in the
///     same call).
///   A second in-memory difference: the fake unit of work has no
///     transaction, so a handler that mutates and then fails leaves the
///     mutations in memory. No Reporting handler mutates before its
///     failure check, so no test asserts entity state after a failed
///     command — it asserts the failure result instead.
///   Named gaps the tests pin down (KpiCoverage, not the spec's §3 table
///     — the D+A track corrected the spec where the event payloads do not
///     carry the input): K27/K36/K42 are NOT fed from PosSaleCompleted
///     (no discount amounts, no tender breakdown, no customer id in the
///     event); K11's value stays null (no unit cost in the stock event);
///     K13's value stays null (no on-hand qty in the event — only the
///     trailing average is read from this service's own K09 history).
/// </summary>
public sealed class HandlerTests
{
    private static readonly DateTimeOffset Day = new(2026, 12, 4, 10, 30, 0, TimeSpan.Zero);
    private const string DayKey = "2026-12-04";
    private const string WeekKey = "2026-W49";
    private const string MonthKey = "2026-12";

    // ------------------------------------------------------------------
    // Dashboards.
    // ------------------------------------------------------------------

    [Fact]
    public async Task CreateDashboard_Succeeds_EmitsDashboardCreated_WithRealId()
    {
        var world = new World();
        var creator = Guid.NewGuid();

        var result = await world.CreateDashboardHandler().Handle(
            new CreateDashboardCommand(
                new CreateDashboardRequest("Store morning", Dashboard.Role, "STORE_MANAGER", true),
                creator),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Name.Should().Be("Store morning");
        result.Value.OwnerType.Should().Be(Dashboard.Role);
        result.Value.CreatedBy.Should().Be(creator);
        world.Dashboards.Items.Should().ContainSingle();
        world.Outbox.Written.Should().ContainSingle();
        var (aggregateType, aggregateId, eventType, payload) = world.Outbox.Written[0];
        aggregateType.Should().Be("Dashboard");
        aggregateId.Should().Be(result.Value.Id);
        aggregateId.Should().NotBe(Guid.Empty);
        eventType.Should().Be(nameof(DashboardCreated));
        var evt = (DashboardCreated)payload;
        evt.DashboardId.Should().Be(result.Value.Id);
        evt.Name.Should().Be("Store morning");
        evt.OwnerType.Should().Be(Dashboard.Role);
        evt.TenantId.Should().Be(world.TenantId);
        world.Uow.SaveChangesCalls.Should().Be(1);
    }

    [Fact]
    public async Task CreateDashboard_InvalidOwnerType_ReturnsValidationFailure()
    {
        var world = new World();

        var result = await world.CreateDashboardHandler().Handle(
            new CreateDashboardCommand(
                new CreateDashboardRequest("X", "TEAM", "R", false), Guid.NewGuid()),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        world.Dashboards.Items.Should().BeEmpty();
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task UpdateDashboard_Succeeds_ForOwner()
    {
        var world = new World();
        var creator = Guid.NewGuid();
        var dashboard = world.SeedDashboard(Dashboard.User, "user-1", creator);

        var result = await world.UpdateDashboardHandler().Handle(
            new UpdateDashboardCommand(dashboard.Id,
                new UpdateDashboardRequest("Renamed", true), creator),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Name.Should().Be("Renamed");
        result.Value.IsDefault.Should().BeTrue();
        world.Outbox.Written.Should().BeEmpty(); // updates emit nothing
    }

    [Fact]
    public async Task UpdateDashboard_Missing_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.UpdateDashboardHandler().Handle(
            new UpdateDashboardCommand(Guid.NewGuid(),
                new UpdateDashboardRequest("X", false), Guid.NewGuid()),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task UpdateDashboard_NonOwner_ReturnsForbidden_RoleDashboard_AnyoneMay()
    {
        var world = new World();
        var creator = Guid.NewGuid();
        var other = Guid.NewGuid();
        var personal = world.SeedDashboard(Dashboard.User, "user-1", creator);
        var role = world.SeedDashboard(Dashboard.Role, "STORE_MANAGER", creator);

        var forbidden = await world.UpdateDashboardHandler().Handle(
            new UpdateDashboardCommand(personal.Id,
                new UpdateDashboardRequest("X", false), other),
            CancellationToken.None);
        forbidden.IsFailure.Should().BeTrue();
        forbidden.Error!.Code.Should().Be("forbidden");

        var allowed = await world.UpdateDashboardHandler().Handle(
            new UpdateDashboardCommand(role.Id,
                new UpdateDashboardRequest("X", false), other),
            CancellationToken.None);
        allowed.IsSuccess.Should().BeTrue();
    }

    [Fact]
    public async Task DeleteDashboard_RemovesDashboardAndItsDashlets()
    {
        var world = new World();
        var creator = Guid.NewGuid();
        var dashboard = world.SeedDashboard(Dashboard.User, "user-1", creator);
        world.SeedDashlet(dashboard.Id, "A", new[] { "K01" }, null, creator);
        world.SeedDashlet(dashboard.Id, "B", new[] { "K08" }, null, creator);
        var other = world.SeedDashboard(Dashboard.User, "user-2", Guid.NewGuid());
        world.SeedDashlet(other.Id, "C", new[] { "K01" }, null, creator);

        var result = await world.DeleteDashboardHandler().Handle(
            new DeleteDashboardCommand(dashboard.Id, creator), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        world.Dashboards.Items.Should().ContainSingle(d => d.Id == other.Id);
        world.Dashlets.Items.Should().ContainSingle(d => d.Title == "C");
    }

    [Fact]
    public async Task DeleteDashboard_Missing_ReturnsNotFound_NonOwner_ReturnsForbidden()
    {
        var world = new World();
        var creator = Guid.NewGuid();
        var dashboard = world.SeedDashboard(Dashboard.User, "user-1", creator);

        var missing = await world.DeleteDashboardHandler().Handle(
            new DeleteDashboardCommand(Guid.NewGuid(), creator), CancellationToken.None);
        missing.Error!.Code.Should().Be("not_found");

        var forbidden = await world.DeleteDashboardHandler().Handle(
            new DeleteDashboardCommand(dashboard.Id, Guid.NewGuid()), CancellationToken.None);
        forbidden.Error!.Code.Should().Be("forbidden");
        world.Dashboards.Items.Should().ContainSingle();
    }

    [Fact]
    public async Task GetDashboardById_Found_And_Missing()
    {
        var world = new World();
        var dashboard = world.SeedDashboard(Dashboard.Role, "STORE_MANAGER", Guid.NewGuid());

        var found = await world.GetDashboardByIdHandler().Handle(
            new GetDashboardByIdQuery(dashboard.Id), CancellationToken.None);
        found.IsSuccess.Should().BeTrue();
        found.Value!.Id.Should().Be(dashboard.Id);

        var missing = await world.GetDashboardByIdHandler().Handle(
            new GetDashboardByIdQuery(Guid.NewGuid()), CancellationToken.None);
        missing.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task ListDashboards_Filters_ByOwnerTypeAndOwnerId()
    {
        var world = new World();
        world.SeedDashboard(Dashboard.Role, "STORE_MANAGER", Guid.NewGuid());
        world.SeedDashboard(Dashboard.Role, "CASHIER", Guid.NewGuid());
        world.SeedDashboard(Dashboard.User, "user-1", Guid.NewGuid());

        var byType = await world.ListDashboardsHandler().Handle(
            new ListDashboardsQuery(new PaginationParams(1, 20), Dashboard.Role, null),
            CancellationToken.None);
        byType.Value!.Total.Should().Be(2);

        var byOwner = await world.ListDashboardsHandler().Handle(
            new ListDashboardsQuery(new PaginationParams(1, 20), null, "user-1"),
            CancellationToken.None);
        byOwner.Value!.Total.Should().Be(1);

        var all = await world.ListDashboardsHandler().Handle(
            new ListDashboardsQuery(new PaginationParams(1, 20), null, null),
            CancellationToken.None);
        all.Value!.Total.Should().Be(3);
    }

    // ------------------------------------------------------------------
    // Dashlets.
    // ------------------------------------------------------------------

    [Fact]
    public async Task AddDashlet_Succeeds_EmitsDashletAdded_WithRealId()
    {
        var world = new World();
        var creator = Guid.NewGuid();
        var dashboard = world.SeedDashboard(Dashboard.User, "user-1", creator);

        var result = await world.AddDashletHandler().Handle(
            new AddDashletCommand(dashboard.Id,
                new AddDashletRequest("Sales today", Dashlet.KpiCard,
                    new[] { "K01", "K08" }, null, KpiDimensions.Empty, null,
                    new DashletPosition(0, 0, 2, 1)),
                creator),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.DashboardId.Should().Be(dashboard.Id);
        result.Value.KpiIds.Should().ContainInOrder("K01", "K08");
        world.Outbox.Written.Should().ContainSingle();
        var (aggregateType, aggregateId, eventType, payload) = world.Outbox.Written[0];
        aggregateType.Should().Be("Dashlet");
        aggregateId.Should().Be(result.Value.Id);
        eventType.Should().Be(nameof(DashletAdded));
        ((DashletAdded)payload).DashboardId.Should().Be(dashboard.Id);
    }

    [Fact]
    public async Task AddDashlet_MissingDashboard_ReturnsNotFound_NonOwner_ReturnsForbidden()
    {
        var world = new World();
        var creator = Guid.NewGuid();
        var dashboard = world.SeedDashboard(Dashboard.User, "user-1", creator);
        var request = new AddDashletRequest("T", Dashlet.KpiCard, new[] { "K01" }, null,
            KpiDimensions.Empty, null, new DashletPosition(0, 0, 1, 1));

        var missing = await world.AddDashletHandler().Handle(
            new AddDashletCommand(Guid.NewGuid(), request, creator), CancellationToken.None);
        missing.Error!.Code.Should().Be("not_found");

        var forbidden = await world.AddDashletHandler().Handle(
            new AddDashletCommand(dashboard.Id, request, Guid.NewGuid()), CancellationToken.None);
        forbidden.Error!.Code.Should().Be("forbidden");
    }

    [Fact]
    public async Task AddDashlet_BothSourcesOrNeither_ReturnsValidation()
    {
        var world = new World();
        var dashboard = world.SeedDashboard(Dashboard.Role, "STORE_MANAGER", Guid.NewGuid());

        var both = await world.AddDashletHandler().Handle(
            new AddDashletCommand(dashboard.Id,
                new AddDashletRequest("T", Dashlet.KpiCard, new[] { "K01" }, "R01",
                    KpiDimensions.Empty, null, new DashletPosition(0, 0, 1, 1)),
                Guid.NewGuid()),
            CancellationToken.None);
        both.Error!.Code.Should().Be("validation");

        var neither = await world.AddDashletHandler().Handle(
            new AddDashletCommand(dashboard.Id,
                new AddDashletRequest("T", Dashlet.KpiCard, Array.Empty<string>(), null,
                    KpiDimensions.Empty, null, new DashletPosition(0, 0, 1, 1)),
                Guid.NewGuid()),
            CancellationToken.None);
        neither.Error!.Code.Should().Be("validation");
        world.Dashlets.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task UpdateDashlet_Succeeds_ForOwner()
    {
        var world = new World();
        var creator = Guid.NewGuid();
        var dashboard = world.SeedDashboard(Dashboard.User, "user-1", creator);
        var dashlet = world.SeedDashlet(dashboard.Id, "Old", new[] { "K01" }, null, creator);

        var result = await world.UpdateDashletHandler().Handle(
            new UpdateDashletCommand(dashlet.Id,
                new UpdateDashletRequest("New", Dashlet.Line, new[] { "K02" }, null,
                    KpiDimensions.Empty, null, new DashletPosition(1, 0, 2, 2)),
                creator),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Title.Should().Be("New");
        result.Value.ChartType.Should().Be(Dashlet.Line);
        result.Value.X.Should().Be(1);
    }

    [Fact]
    public async Task UpdateDashlet_Missing_ReturnsNotFound_NonOwner_ReturnsForbidden()
    {
        var world = new World();
        var creator = Guid.NewGuid();
        var dashboard = world.SeedDashboard(Dashboard.User, "user-1", creator);
        var dashlet = world.SeedDashlet(dashboard.Id, "T", new[] { "K01" }, null, creator);
        var request = new UpdateDashletRequest("T", Dashlet.KpiCard, new[] { "K01" }, null,
            KpiDimensions.Empty, null, new DashletPosition(0, 0, 1, 1));

        var missing = await world.UpdateDashletHandler().Handle(
            new UpdateDashletCommand(Guid.NewGuid(), request, creator), CancellationToken.None);
        missing.Error!.Code.Should().Be("not_found");

        var forbidden = await world.UpdateDashletHandler().Handle(
            new UpdateDashletCommand(dashlet.Id, request, Guid.NewGuid()), CancellationToken.None);
        forbidden.Error!.Code.Should().Be("forbidden");
    }

    [Fact]
    public async Task RemoveDashlet_Succeeds_And_Missing_ReturnsNotFound()
    {
        var world = new World();
        var creator = Guid.NewGuid();
        var dashboard = world.SeedDashboard(Dashboard.User, "user-1", creator);
        var dashlet = world.SeedDashlet(dashboard.Id, "T", new[] { "K01" }, null, creator);

        var result = await world.RemoveDashletHandler().Handle(
            new RemoveDashletCommand(dashlet.Id, creator), CancellationToken.None);
        result.IsSuccess.Should().BeTrue();
        world.Dashlets.Items.Should().BeEmpty();

        var missing = await world.RemoveDashletHandler().Handle(
            new RemoveDashletCommand(Guid.NewGuid(), creator), CancellationToken.None);
        missing.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task ReorderDashlets_ReassignsRowsInGivenOrder()
    {
        var world = new World();
        var creator = Guid.NewGuid();
        var dashboard = world.SeedDashboard(Dashboard.User, "user-1", creator);
        var a = world.SeedDashlet(dashboard.Id, "A", new[] { "K01" }, null, creator,
            new DashletPosition(0, 0, 2, 1));
        var b = world.SeedDashlet(dashboard.Id, "B", new[] { "K08" }, null, creator,
            new DashletPosition(0, 1, 2, 1));
        var c = world.SeedDashlet(dashboard.Id, "C", new[] { "K09" }, null, creator,
            new DashletPosition(0, 2, 2, 1));

        var result = await world.ReorderDashletsHandler().Handle(
            new ReorderDashletsCommand(dashboard.Id, new[] { c.Id, a.Id, b.Id }, creator),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Select(d => d.Id).Should().ContainInOrder(c.Id, a.Id, b.Id);
        result.Value![0].Y.Should().Be(0);
        result.Value![1].Y.Should().Be(1);
        result.Value![2].Y.Should().Be(2);
        result.Value![0].X.Should().Be(0); // X kept
        world.Dashlets.Items.Single(d => d.Id == c.Id).Position.Y.Should().Be(0);
    }

    [Fact]
    public async Task ReorderDashlets_SetMismatch_ReturnsValidation()
    {
        var world = new World();
        var creator = Guid.NewGuid();
        var dashboard = world.SeedDashboard(Dashboard.User, "user-1", creator);
        var a = world.SeedDashlet(dashboard.Id, "A", new[] { "K01" }, null, creator);
        world.SeedDashlet(dashboard.Id, "B", new[] { "K08" }, null, creator);

        var result = await world.ReorderDashletsHandler().Handle(
            new ReorderDashletsCommand(dashboard.Id, new[] { a.Id }, creator),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task GetDashboardWithDashlets_ReturnsTilesInPositionOrder()
    {
        var world = new World();
        var creator = Guid.NewGuid();
        var dashboard = world.SeedDashboard(Dashboard.Role, "STORE_MANAGER", creator);
        world.SeedDashlet(dashboard.Id, "Second", new[] { "K08" }, null, creator,
            new DashletPosition(0, 1, 1, 1));
        world.SeedDashlet(dashboard.Id, "First", new[] { "K01" }, null, creator,
            new DashletPosition(0, 0, 1, 1));
        world.SeedDashlet(dashboard.Id, "Right", new[] { "K09" }, null, creator,
            new DashletPosition(1, 0, 1, 1));

        var result = await world.GetDashboardWithDashletsHandler().Handle(
            new GetDashboardWithDashletsQuery(dashboard.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Dashboard.Id.Should().Be(dashboard.Id);
        result.Value.Dashlets.Select(d => d.Title)
            .Should().ContainInOrder("First", "Right", "Second");
    }

    // ------------------------------------------------------------------
    // Definitions + seed.
    // ------------------------------------------------------------------

    [Fact]
    public async Task DefinitionSeeder_Seeds52KpisAnd24Reports_Once()
    {
        var world = new World();

        var first = await world.Seeder.EnsureSeededAsync(world.TenantId, CancellationToken.None);
        first.IsSuccess.Should().BeTrue();
        world.KpiDefinitions.Items.Should().HaveCount(52);
        world.KpiDefinitions.Items.Select(d => d.KpiId).Should().Contain("K01", "K52");
        world.ReportDefinitions.Items.Should().HaveCount(24);
        world.ReportDefinitions.Items.Select(d => d.ReportId).Should().Contain("R01", "R24");

        var second = await world.Seeder.EnsureSeededAsync(world.TenantId, CancellationToken.None);
        second.IsSuccess.Should().BeTrue();
        world.KpiDefinitions.Items.Should().HaveCount(52); // never overwrites, never duplicates
        world.ReportDefinitions.Items.Should().HaveCount(24);
    }

    [Fact]
    public async Task GetKpiDefinition_SeedsOnFirstRead_And_Missing_ReturnsNotFound()
    {
        var world = new World();

        var found = await world.GetKpiDefinitionHandler().Handle(
            new GetKpiDefinitionQuery("K08"), CancellationToken.None);
        found.IsSuccess.Should().BeTrue();
        found.Value!.KpiId.Should().Be("K08");
        found.Value.Name.Should().Contain("Average Bill Value");
        world.KpiDefinitions.Items.Should().HaveCount(52);

        var missing = await world.GetKpiDefinitionHandler().Handle(
            new GetKpiDefinitionQuery("K99"), CancellationToken.None);
        missing.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task ListKpiDefinitions_Returns52_FilteredByDomain()
    {
        var world = new World();

        var all = await world.ListKpiDefinitionsHandler().Handle(
            new ListKpiDefinitionsQuery(new PaginationParams(1, 100), null),
            CancellationToken.None);
        all.Value!.Total.Should().Be(52);

        var sales = await world.ListKpiDefinitionsHandler().Handle(
            new ListKpiDefinitionsQuery(new PaginationParams(1, 100), "Sales & Margin"),
            CancellationToken.None);
        sales.Value!.Total.Should().Be(10); // K01–K10
        sales.Value.Items.Should().OnlyContain(d => d.Domain == "Sales & Margin");
    }

    [Fact]
    public async Task GetReportDefinition_SeedsOnFirstRead_And_ListReturns24()
    {
        var world = new World();

        var found = await world.GetReportDefinitionHandler().Handle(
            new GetReportDefinitionQuery("R01"), CancellationToken.None);
        found.IsSuccess.Should().BeTrue();
        found.Value!.ReportId.Should().Be("R01");
        found.Value.KpiIds.Should().ContainInOrder("K01", "K02", "K06", "K08", "K09", "K36");

        var all = await world.ListReportDefinitionsHandler().Handle(
            new ListReportDefinitionsQuery(new PaginationParams(1, 100), null),
            CancellationToken.None);
        all.Value!.Total.Should().Be(24);

        var missing = await world.GetReportDefinitionHandler().Handle(
            new GetReportDefinitionQuery("R99"), CancellationToken.None);
        missing.Error!.Code.Should().Be("not_found");
    }

    // ------------------------------------------------------------------
    // KPI values + snapshots.
    // ------------------------------------------------------------------

    [Fact]
    public async Task GetKpiValue_Found_And_Missing()
    {
        var world = new World();
        var value = world.SeedKpiValue("K01", DayKey, KpiDimensions.ForStore(Guid.NewGuid()),
            new Dictionary<string, decimal> { ["netSales"] = 330m });

        var found = await world.GetKpiValueHandler().Handle(
            new GetKpiValueQuery("K01", DayKey, value.Dimensions), CancellationToken.None);
        found.IsSuccess.Should().BeTrue();
        found.Value!.Value.Should().Be(330m);

        var missing = await world.GetKpiValueHandler().Handle(
            new GetKpiValueQuery("K01", "2026-12-05", value.Dimensions), CancellationToken.None);
        missing.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task ListKpiValues_Filters_ByKpiAndPeriod()
    {
        var world = new World();
        var dims = KpiDimensions.ForStore(Guid.NewGuid());
        world.SeedKpiValue("K01", DayKey, dims, new Dictionary<string, decimal> { ["netSales"] = 1m });
        world.SeedKpiValue("K08", DayKey, dims, new Dictionary<string, decimal> { ["netSales"] = 1m, ["billCount"] = 1m });
        world.SeedKpiValue("K01", "2026-12-05", dims, new Dictionary<string, decimal> { ["netSales"] = 1m });

        var byKpi = await world.ListKpiValuesHandler().Handle(
            new ListKpiValuesQuery(new PaginationParams(1, 20), "K01", null),
            CancellationToken.None);
        byKpi.Value!.Total.Should().Be(2);

        var byPeriod = await world.ListKpiValuesHandler().Handle(
            new ListKpiValuesQuery(new PaginationParams(1, 20), null, DayKey),
            CancellationToken.None);
        byPeriod.Value!.Total.Should().Be(2);
    }

    [Fact]
    public async Task RecomputeReport_CreatesCurrentSnapshot_FromValueRows()
    {
        var world = new World();
        await world.Seeder.EnsureSeededAsync(world.TenantId, CancellationToken.None);
        var storeId = Guid.NewGuid();
        var dims = KpiDimensions.ForStore(storeId);
        world.SeedKpiValue("K01", DayKey, dims, new Dictionary<string, decimal> { ["netSales"] = 18450m });
        world.SeedKpiValue("K08", DayKey, dims, new Dictionary<string, decimal> { ["netSales"] = 18450m, ["billCount"] = 62m });

        var result = await world.RecomputeReportHandler().Handle(
            new RecomputeReportCommand(new RecomputeReportRequest("R01", DayKey, dims)),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.ReportId.Should().Be("R01");
        result.Value.Status.Should().Be(ReportSnapshot.Current);
        result.Value.Values["K01"].Should().Be(18450m);
        result.Value.Values["K08"].Should().BeApproximately(18450m / 62m, 0.001m);
        result.Value.Values["K06"].Should().BeNull(); // no K06 row: null, never invented
        result.Value.Values["K36"].Should().BeNull();
        world.Outbox.Written.Should().ContainSingle();
        var (aggregateType, aggregateId, eventType, _) = world.Outbox.Written[0];
        aggregateType.Should().Be("ReportSnapshot");
        aggregateId.Should().Be(result.Value.Id);
        eventType.Should().Be(nameof(ReportSnapshotComputed));
    }

    [Fact]
    public async Task RecomputeReport_UnknownReport_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.RecomputeReportHandler().Handle(
            new RecomputeReportCommand(new RecomputeReportRequest("R99", DayKey, KpiDimensions.Empty)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task RecomputeReport_RefreshesExistingSnapshot_WithNewValues()
    {
        var world = new World();
        await world.Seeder.EnsureSeededAsync(world.TenantId, CancellationToken.None);
        var dims = KpiDimensions.Empty;
        world.SeedKpiValue("K01", DayKey, dims, new Dictionary<string, decimal> { ["netSales"] = 100m });

        var first = await world.RecomputeReportHandler().Handle(
            new RecomputeReportCommand(new RecomputeReportRequest("R01", DayKey, dims)),
            CancellationToken.None);
        first.Value!.Values["K01"].Should().Be(100m);

        // The value row changes; the recompute overwrites the same snapshot.
        var row = world.KpiValues.Items.Single(v => v.KpiId == "K01");
        row.AddToComponent("netSales", 50m);
        var second = await world.RecomputeReportHandler().Handle(
            new RecomputeReportCommand(new RecomputeReportRequest("R01", DayKey, dims)),
            CancellationToken.None);
        second.Value!.Id.Should().Be(first.Value.Id);
        second.Value.Values["K01"].Should().Be(150m);
        second.Value.Status.Should().Be(ReportSnapshot.Current);
        world.ReportSnapshots.Items.Should().ContainSingle();
    }

    [Fact]
    public async Task GetReportSnapshot_Found_And_ListFilters_ByStatus()
    {
        var world = new World();
        await world.Seeder.EnsureSeededAsync(world.TenantId, CancellationToken.None);
        var dims = KpiDimensions.Empty;
        var snapshot = await world.RecomputeReportHandler().Handle(
            new RecomputeReportCommand(new RecomputeReportRequest("R01", DayKey, dims)),
            CancellationToken.None);
        snapshot.Value!.Id.Should().NotBe(Guid.Empty);

        var found = await world.GetReportSnapshotHandler().Handle(
            new GetReportSnapshotQuery(snapshot.Value.Id), CancellationToken.None);
        found.IsSuccess.Should().BeTrue();

        var current = await world.ListReportSnapshotsHandler().Handle(
            new ListReportSnapshotsQuery(new PaginationParams(1, 20), "R01", DayKey, ReportSnapshot.Current),
            CancellationToken.None);
        current.Value!.Total.Should().Be(1);

        var stale = await world.ListReportSnapshotsHandler().Handle(
            new ListReportSnapshotsQuery(new PaginationParams(1, 20), null, null, ReportSnapshot.Stale),
            CancellationToken.None);
        stale.Value!.Total.Should().Be(0);
    }

    // ------------------------------------------------------------------
    // KpiValueUpdater.
    // ------------------------------------------------------------------

    [Fact]
    public async Task Updater_AddDelta_SumsAcrossCalls_AndDerives()
    {
        var world = new World();
        var dims = KpiDimensions.ForStore(Guid.NewGuid());

        await world.Updater.AddDeltaAsync(world.TenantId, "K08", DayKey, dims,
            new Dictionary<string, decimal> { ["netSales"] = 330m, ["billCount"] = 1m },
            "e1", CancellationToken.None);
        var row = await world.Updater.AddDeltaAsync(world.TenantId, "K08", DayKey, dims,
            new Dictionary<string, decimal> { ["netSales"] = 170m, ["billCount"] = 1m },
            "e2", CancellationToken.None);

        row.Value!.Components["netSales"].Should().Be(500m);
        row.Value.Value.Should().Be(250m);
        row.Value.UpdateMode.Should().Be(KpiValue.Additive);
        world.KpiValues.Items.Should().ContainSingle(); // same key: one row
    }

    [Fact]
    public async Task Updater_SetComponents_Replaces_NeverAdds()
    {
        var world = new World();
        var dims = KpiDimensions.ForSkuInStore(Guid.NewGuid(), Guid.NewGuid());

        await world.Updater.SetComponentsAsync(world.TenantId, "K47", MonthKey, dims,
            KpiValue.Recorded,
            new Dictionary<string, decimal> { ["wape"] = 25m, ["bias"] = 25m },
            "e1", CancellationToken.None);
        var row = await world.Updater.SetComponentsAsync(world.TenantId, "K47", MonthKey, dims,
            KpiValue.Recorded,
            new Dictionary<string, decimal> { ["wape"] = 10m, ["bias"] = -5m },
            "e2", CancellationToken.None);

        row.Value!.Components["wape"].Should().Be(10m);
        row.Value.Components["bias"].Should().Be(-5m);
        row.Value.Value.Should().Be(10m);
        world.KpiValues.Items.Should().ContainSingle();
    }

    [Fact]
    public async Task Updater_EnsureSeen_FirstTimeTrue_SecondTimeFalse()
    {
        var world = new World();
        var dims = KpiDimensions.Empty;

        var first = await world.Updater.EnsureSeenAsync(world.TenantId, "K43", MonthKey,
            dims, "customer-1", "e1", CancellationToken.None);
        first.Value.Should().BeTrue();

        var second = await world.Updater.EnsureSeenAsync(world.TenantId, "K43", MonthKey,
            dims, "customer-1", "e2", CancellationToken.None);
        second.Value.Should().BeFalse();
        world.KpiValues.Items.Should().ContainSingle();
    }

    [Fact]
    public async Task Updater_MarksOverlappingCurrentSnapshotsStale()
    {
        var world = new World();
        await world.Seeder.EnsureSeededAsync(world.TenantId, CancellationToken.None);
        var storeId = Guid.NewGuid();
        var dims = KpiDimensions.ForStore(storeId);
        world.SeedKpiValue("K01", DayKey, dims, new Dictionary<string, decimal> { ["netSales"] = 100m });
        var snapshot = await world.RecomputeReportHandler().Handle(
            new RecomputeReportCommand(new RecomputeReportRequest("R01", DayKey, dims)),
            CancellationToken.None);
        snapshot.Value!.Status.Should().Be(ReportSnapshot.Current);

        // Same period, same store, KPI in the report → STALE.
        await world.Updater.AddDeltaAsync(world.TenantId, "K01", DayKey, dims,
            new Dictionary<string, decimal> { ["netSales"] = 50m }, "e1", CancellationToken.None);
        world.ReportSnapshots.Items.Single().Status.Should().Be(ReportSnapshot.Stale);
    }

    [Fact]
    public async Task Updater_DoesNotStale_NonOverlappingOrUnlistedKpi()
    {
        var world = new World();
        await world.Seeder.EnsureSeededAsync(world.TenantId, CancellationToken.None);
        var storeId = Guid.NewGuid();
        var dims = KpiDimensions.ForStore(storeId);
        world.SeedKpiValue("K01", DayKey, dims, new Dictionary<string, decimal> { ["netSales"] = 100m });
        await world.RecomputeReportHandler().Handle(
            new RecomputeReportCommand(new RecomputeReportRequest("R01", DayKey, dims)),
            CancellationToken.None);

        // Different store: the snapshot's store does not overlap.
        await world.Updater.AddDeltaAsync(world.TenantId, "K01", DayKey,
            KpiDimensions.ForStore(Guid.NewGuid()),
            new Dictionary<string, decimal> { ["netSales"] = 50m }, "e1", CancellationToken.None);
        world.ReportSnapshots.Items.Single().Status.Should().Be(ReportSnapshot.Current);

        // KPI not in R01 (R01 lists K01, K02, K06, K08, K09, K36): K47 is not listed.
        await world.Updater.AddDeltaAsync(world.TenantId, "K47", DayKey, dims,
            new Dictionary<string, decimal> { ["wape"] = 1m }, "e2", CancellationToken.None);
        world.ReportSnapshots.Items.Single().Status.Should().Be(ReportSnapshot.Current);
    }

    // ------------------------------------------------------------------
    // Consumers.
    // ------------------------------------------------------------------

    private static PosSaleCompleted SaleEvent(Guid tenantId, Guid storeId, Guid saleId,
        decimal grandTotal, params (Guid Sku, decimal Qty)[] lines) => new(
        tenantId, saleId, "INV-1", storeId, Guid.NewGuid(), Guid.NewGuid(), grandTotal,
        lines.Select(l => new PosSaleLineItem(l.Sku, l.Qty, null)).ToList(), Day);

    [Fact]
    public async Task SaleConsumer_FeedsK01_K02_K04_K05_K08_K09_K47()
    {
        var world = new World();
        var storeId = Guid.NewGuid();
        var skuA = Guid.NewGuid();
        var skuB = Guid.NewGuid();

        var result = await world.SaleHandler().HandleAsync(
            SaleEvent(world.TenantId, storeId, Guid.NewGuid(), 330m, (skuA, 1m), (skuB, 2m)),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        world.Outbox.Written.Should().BeEmpty(); // consumers emit no outbox events
        world.Uow.SaveChangesCalls.Should().Be(1);

        var k01 = world.KpiValues.Items.Single(v => v.KpiId == "K01");
        k01.Period.Should().Be(DayKey);
        k01.Dimensions.StoreId.Should().Be(storeId);
        k01.Components["netSales"].Should().Be(330m);
        k01.Value.Should().Be(330m);
        world.KpiValues.Items.Single(v => v.KpiId == "K02").Components["netSales"].Should().Be(330m);
        world.KpiValues.Items.Single(v => v.KpiId == "K04").Components["netSales"].Should().Be(330m);

        var k05a = world.KpiValues.Items.Single(v => v.KpiId == "K05" && v.Dimensions.SkuId == skuA);
        k05a.Period.Should().Be(WeekKey);
        k05a.Components["unitsSold"].Should().Be(1m);
        k05a.Value.Should().Be(1m);
        world.KpiValues.Items.Single(v => v.KpiId == "K05" && v.Dimensions.SkuId == skuB)
            .Components["unitsSold"].Should().Be(2m);

        var k08 = world.KpiValues.Items.Single(v => v.KpiId == "K08");
        k08.Components["netSales"].Should().Be(330m);
        k08.Components["billCount"].Should().Be(1m);
        k08.Value.Should().Be(330m);

        var k09 = world.KpiValues.Items.Single(v => v.KpiId == "K09");
        k09.Components["unitsSold"].Should().Be(3m);
        k09.Components["billCount"].Should().Be(1m);
        k09.Value.Should().Be(3m);

        // K47 actuals input: actual qty per SKU/store/month, value stays null (no WAPE yet).
        var k47a = world.KpiValues.Items.Single(v => v.KpiId == "K47" && v.Dimensions.SkuId == skuA);
        k47a.Period.Should().Be(MonthKey);
        k47a.Components["actualQty"].Should().Be(1m);
        k47a.Value.Should().BeNull();
    }

    [Fact]
    public async Task SaleConsumer_Redelivery_IsNoOp()
    {
        var world = new World();
        var saleId = Guid.NewGuid();
        var evt = SaleEvent(world.TenantId, Guid.NewGuid(), saleId, 330m, (Guid.NewGuid(), 1m));

        await world.SaleHandler().HandleAsync(evt, CancellationToken.None);
        var again = await world.SaleHandler().HandleAsync(evt, CancellationToken.None);

        again.IsSuccess.Should().BeTrue();
        world.KpiValues.Items.Single(v => v.KpiId == "K01").Components["netSales"].Should().Be(330m);
        world.Inbox.Recorded.Should().ContainSingle(e => e == $"PosSaleCompleted:{saleId}");
    }

    [Fact]
    public async Task VoidConsumer_ReversesSaleComponents_WithNegativeDeltas()
    {
        var world = new World();
        var storeId = Guid.NewGuid();
        var saleId = Guid.NewGuid();
        var sku = Guid.NewGuid();
        await world.SaleHandler().HandleAsync(
            SaleEvent(world.TenantId, storeId, saleId, 330m, (sku, 1m)), CancellationToken.None);

        var result = await world.VoidHandler().HandleAsync(
            new PosSaleVoided(world.TenantId, saleId, "INV-1", storeId, 330m,
                new[] { new PosSaleLineItem(sku, 1m, null) }, Day),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        world.KpiValues.Items.Single(v => v.KpiId == "K01").Components["netSales"].Should().Be(0m);
        world.KpiValues.Items.Single(v => v.KpiId == "K08").Components["billCount"].Should().Be(0m);
        world.KpiValues.Items.Single(v => v.KpiId == "K08").Value.Should().BeNull();
        world.KpiValues.Items.Single(v => v.KpiId == "K09").Components["unitsSold"].Should().Be(0m);
        world.KpiValues.Items.Single(v => v.KpiId == "K47").Components["actualQty"].Should().Be(0m);
    }

    [Fact]
    public async Task DayCloseConsumer_FeedsK38_And_K40()
    {
        var world = new World();
        var storeId = Guid.NewGuid();

        var result = await world.DayCloseHandler().HandleAsync(
            new PosDaySessionClosed(world.TenantId, Guid.NewGuid(), storeId, Guid.NewGuid(),
                5330m, 5330m, 0m, Day),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        var k38 = world.KpiValues.Items.Single(v => v.KpiId == "K38");
        k38.Components["countedCash"].Should().Be(5330m);
        k38.Components["expectedCash"].Should().Be(5330m);
        k38.Components["variance"].Should().Be(0m);
        k38.Value.Should().BeNull(); // the rate stays null: cash sales are not in the close event
        var k40 = world.KpiValues.Items.Single(v => v.KpiId == "K40");
        k40.Components["closedSessions"].Should().Be(1m);
        k40.Value.Should().BeNull();
    }

    [Fact]
    public async Task StockReceivedConsumer_FeedsK11_K13_K15_ValuesStayNull()
    {
        var world = new World();
        var storeId = Guid.NewGuid();
        var sku = Guid.NewGuid();
        var docId = Guid.NewGuid();

        var result = await world.StockReceivedHandler().HandleAsync(
            new InventoryStockReceived(world.TenantId, sku, storeId, 10m, "GRN", docId, Day),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        var k11 = world.KpiValues.Items.Single(v => v.KpiId == "K11");
        k11.Period.Should().Be(MonthKey);
        k11.Components["qtyReceived"].Should().Be(10m);
        k11.Value.Should().BeNull(); // ageing value needs unit cost — not in the event
        var k13 = world.KpiValues.Items.Single(v => v.KpiId == "K13");
        k13.Components["qtyReceived"].Should().Be(10m);
        k13.Components["avgDailyQtySold"].Should().Be(0m); // no K09 history for this SKU
        k13.Value.Should().BeNull(); // on-hand qty is not in the event
        var k15 = world.KpiValues.Items.Single(v => v.KpiId == "K15");
        k15.Components["qtyReceived"].Should().Be(10m);
        k15.Value.Should().BeNull();
    }

    [Fact]
    public async Task StockReceivedConsumer_ReadsTrailingK09History_ForK13Average()
    {
        var world = new World();
        var storeId = Guid.NewGuid();
        var sku = Guid.NewGuid();
        // One K09 row for yesterday, per-SKU, 28 units sold → trailing average 1/day.
        var k09 = KpiValue.Create(world.TenantId, "K09", "2026-12-03",
            KpiDimensions.ForSkuInStore(sku, storeId), KpiValue.Additive).Value!;
        k09.AddToComponent("unitsSold", 28m);
        k09.AddToComponent("billCount", 1m);
        world.KpiValues.Seed(k09);

        await world.StockReceivedHandler().HandleAsync(
            new InventoryStockReceived(world.TenantId, sku, storeId, 10m, "GRN",
                Guid.NewGuid(), Day),
            CancellationToken.None);

        world.KpiValues.Items.Single(v => v.KpiId == "K13")
            .Components["avgDailyQtySold"].Should().Be(1m);
    }

    [Fact]
    public async Task StockAdjustedConsumer_FeedsK17_And_K20_OnlyOnNegativeDelta()
    {
        var world = new World();
        var storeId = Guid.NewGuid();
        var sku = Guid.NewGuid();

        var negative = await world.StockAdjustedHandler().HandleAsync(
            new InventoryStockAdjusted(world.TenantId, Guid.NewGuid(), sku, storeId, -3m,
                "DAMAGED", Day),
            CancellationToken.None);
        negative.IsSuccess.Should().BeTrue();

        var k17 = world.KpiValues.Items.Single(v => v.KpiId == "K17");
        k17.Components["varianceQty"].Should().Be(3m);
        k17.Components["adjustmentCount"].Should().Be(1m);
        k17.Value.Should().BeNull(); // Σ ledger qty counted is not in the event
        var k20 = world.KpiValues.Items.Single(v => v.KpiId == "K20");
        k20.Components["shortageQty"].Should().Be(3m);
        k20.Value.Should().BeNull();

        var positive = await world.StockAdjustedHandler().HandleAsync(
            new InventoryStockAdjusted(world.TenantId, Guid.NewGuid(), sku, storeId, 2m,
                "FOUND", Day),
            CancellationToken.None);
        positive.IsSuccess.Should().BeTrue();
        k17.Components["varianceQty"].Should().Be(5m);
        k17.Components["adjustmentCount"].Should().Be(2m);
        k20.Components["shortageQty"].Should().Be(3m); // positive deltas never feed K20
    }

    [Fact]
    public async Task StockAdjustedConsumer_CycleCount_RedeliveryIsNoOp()
    {
        var world = new World();
        var evt = new InventoryStockAdjusted(world.TenantId, null, Guid.NewGuid(),
            Guid.NewGuid(), -1m, "CYCLE_COUNT", Day);

        await world.StockAdjustedHandler().HandleAsync(evt, CancellationToken.None);
        var again = await world.StockAdjustedHandler().HandleAsync(evt, CancellationToken.None);

        again.IsSuccess.Should().BeTrue();
        world.KpiValues.Items.Single(v => v.KpiId == "K17")
            .Components["varianceQty"].Should().Be(1m);
    }

    [Fact]
    public async Task ReturnsConsumer_FeedsK31_K32_K33()
    {
        var world = new World();
        var storeId = Guid.NewGuid();
        var skuA = Guid.NewGuid();
        var skuB = Guid.NewGuid();
        var returnId = Guid.NewGuid();

        var received = await world.ReturnsHandler().HandleAsync(
            new ReturnReceived(world.TenantId, returnId, "RET-1", "POS_SALE", Guid.NewGuid(),
                storeId,
                new[]
                {
                    new ReturnLineItem(skuA, 2m, 0m, 0m, "GOOD"),
                    new ReturnLineItem(skuB, 1m, 0m, 0m, "DAMAGED"),
                }, Day),
            CancellationToken.None);
        received.IsSuccess.Should().BeTrue();

        world.KpiValues.Items.Single(v => v.KpiId == "K31" && v.Dimensions.SkuId == skuA)
            .Components["unitsReturned"].Should().Be(2m);
        var k32 = world.KpiValues.Items.Single(v => v.KpiId == "K32");
        k32.Components["condition_good"].Should().Be(2m);
        k32.Components["condition_damaged"].Should().Be(1m);
        k32.Value.Should().BeNull(); // the reason mix stays null: no reason code in the event

        var refunded = await world.ReturnsHandler().HandleAsync(
            new ReturnRefunded(world.TenantId, returnId, Guid.NewGuid(), "POS_SALE",
                Guid.NewGuid(), storeId, 100m, "UPI",
                new[] { new ReturnLineItem(skuA, 2m, 2m, 0m, "GOOD") }, Day),
            CancellationToken.None);
        refunded.IsSuccess.Should().BeTrue();
        var k33 = world.KpiValues.Items.Single(v => v.KpiId == "K33");
        k33.Components["refundedAmount"].Should().Be(100m);
        k33.Value.Should().BeNull();
    }

    [Fact]
    public async Task OrdersConsumer_FeedsK49Counts()
    {
        var world = new World();

        await world.OrdersHandler().HandleAsync(
            new OrderConfirmed(world.TenantId, Guid.NewGuid(), "ORD-1", Guid.NewGuid(), Guid.NewGuid(),
                Guid.NewGuid(), 1000m, Array.Empty<OrderLineItem>(), Day),
            CancellationToken.None);
        await world.OrdersHandler().HandleAsync(
            new OrderFulfilmentDispatched(world.TenantId, Guid.NewGuid(), Guid.NewGuid(), null,
                Array.Empty<OrderLineItem>(), Day),
            CancellationToken.None);
        await world.OrdersHandler().HandleAsync(
            new OrderDelivered(world.TenantId, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
                "Delhivery", "TRK-1", Day),
            CancellationToken.None);

        var k49 = world.KpiValues.Items.Single(v => v.KpiId == "K49");
        k49.Period.Should().Be(DayKey);
        k49.Dimensions.Should().Be(KpiDimensions.Empty); // one shared key, no channel
        k49.Components["ordersConfirmed"].Should().Be(1m);
        k49.Components["ordersDispatched"].Should().Be(1m);
        k49.Components["ordersDelivered"].Should().Be(1m);
        k49.Value.Should().BeNull(); // OTIF % stays null: promise dates are not in the events
    }

    [Fact]
    public async Task GoodsReceivedConsumer_FeedsK18_K22_K23()
    {
        var world = new World();
        var storeId = Guid.NewGuid();
        var skuA = Guid.NewGuid();
        var skuB = Guid.NewGuid();

        var result = await world.GoodsReceivedHandler().HandleAsync(
            new ProcurementGoodsReceived(world.TenantId, Guid.NewGuid(), "GRN-1",
                Guid.NewGuid(), storeId,
                new[]
                {
                    new ProcurementGoodsReceivedLineItem(skuA, Guid.NewGuid(), 5m, null),
                    new ProcurementGoodsReceivedLineItem(skuB, Guid.NewGuid(), 3m, null),
                }, Day),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        world.KpiValues.Items.Single(v => v.KpiId == "K18")
            .Components["qtySupplied"].Should().Be(8m);
        world.KpiValues.Items.Single(v => v.KpiId == "K22" && v.Dimensions.SkuId == skuA)
            .Components["qtyAccepted"].Should().Be(5m);
        world.KpiValues.Items.Single(v => v.KpiId == "K22" && v.Dimensions.SkuId == skuB)
            .Components["qtyAccepted"].Should().Be(3m);
        world.KpiValues.Items.Single(v => v.KpiId == "K23")
            .Components["receiptCount"].Should().Be(1m);
        world.KpiValues.Items.Single(v => v.KpiId == "K18").Value.Should().BeNull();
    }

    [Fact]
    public async Task InvoiceMatchConsumer_FeedsK24_K26_MatchThenMismatch()
    {
        var world = new World();
        var invoiceId = Guid.NewGuid();

        var matched = await world.InvoiceMatchHandler().HandleAsync(
            new ProcurementInvoiceMatched(world.TenantId, invoiceId, "INV-1",
                Guid.NewGuid(), Guid.NewGuid(), 75m, Day),
            CancellationToken.None);
        matched.IsSuccess.Should().BeTrue();

        var k24 = world.KpiValues.Items.Single(v => v.KpiId == "K24");
        k24.Components["priceVariance"].Should().Be(75m);
        k24.Value.Should().Be(75m);
        var k26 = world.KpiValues.Items.Single(v => v.KpiId == "K26");
        k26.Components["matchedCount"].Should().Be(1m);
        k26.Components["processedCount"].Should().Be(1m);
        k26.Value.Should().BeNull(); // no mismatch yet: no rate

        var mismatched = await world.InvoiceMatchHandler().HandleAsync(
            new ProcurementInvoiceMismatch(world.TenantId, Guid.NewGuid(), "INV-2",
                Guid.NewGuid(), Guid.NewGuid(), 40m, Day),
            CancellationToken.None);
        mismatched.IsSuccess.Should().BeTrue();

        k24.Components["priceVariance"].Should().Be(75m); // a mismatch never feeds PPV
        k24.Components["mismatchVariance"].Should().Be(40m);
        k26.Components["mismatchCount"].Should().Be(1m);
        k26.Components["processedCount"].Should().Be(2m);
        k26.Value.Should().Be(50m); // 1 ÷ 2 × 100
    }

    [Fact]
    public async Task LoyaltyConsumer_FeedsK44_And_K43DistinctMembers()
    {
        var world = new World();
        var account1 = Guid.NewGuid();
        var account2 = Guid.NewGuid();
        var customer1 = Guid.NewGuid();
        var customer2 = Guid.NewGuid();

        await world.LoyaltyHandler().HandleAsync(
            new LoyaltyPointsEarned(world.TenantId, customer1, account1, null, 120, 120, Day),
            CancellationToken.None);
        await world.LoyaltyHandler().HandleAsync(
            new LoyaltyPointsRedeemed(world.TenantId, customer1, account1, null, 40, 80,
                Day.AddMinutes(1)),
            CancellationToken.None);
        await world.LoyaltyHandler().HandleAsync(
            new LoyaltyPointsAdjusted(world.TenantId, customer1, account1, null, -30, 50,
                Day.AddMinutes(2)),
            CancellationToken.None);
        await world.LoyaltyHandler().HandleAsync(
            new LoyaltyPointsEarned(world.TenantId, customer2, account2, null, 50, 50,
                Day.AddMinutes(3)),
            CancellationToken.None);

        var k44 = world.KpiValues.Items.Single(v => v.KpiId == "K44");
        k44.Components["pointsEarned"].Should().Be(170m);
        k44.Components["pointsRedeemed"].Should().Be(40m);
        k44.Components["pointsAdjusted"].Should().Be(-30m);
        k44.Value.Should().BeNull(); // liability stays null: value per point is a policy input
        var k43 = world.KpiValues.Items.Single(v => v.KpiId == "K43");
        k43.Components["activeMembers"].Should().Be(2m); // two distinct customers, not four events
    }

    [Fact]
    public async Task LoyaltyConsumer_Redelivery_DoesNotDoubleCountMember()
    {
        var world = new World();
        var evt = new LoyaltyPointsEarned(world.TenantId, Guid.NewGuid(), Guid.NewGuid(),
            null, 120, 120, Day);

        await world.LoyaltyHandler().HandleAsync(evt, CancellationToken.None);
        await world.LoyaltyHandler().HandleAsync(evt, CancellationToken.None);

        world.KpiValues.Items.Single(v => v.KpiId == "K44")
            .Components["pointsEarned"].Should().Be(120m);
        world.KpiValues.Items.Single(v => v.KpiId == "K43")
            .Components["activeMembers"].Should().Be(1m);
    }

    [Fact]
    public async Task ForecastEvaluatedConsumer_RecordsK47AsStated()
    {
        var world = new World();
        var sku = Guid.NewGuid();
        var storeId = Guid.NewGuid();

        var result = await world.ForecastEvaluatedHandler().HandleAsync(
            new ForecastEvaluated(world.TenantId, Guid.NewGuid(), Guid.NewGuid(), sku, storeId,
                "2026-12", 25m, 25m, Day),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        var k47 = world.KpiValues.Items.Single(v => v.KpiId == "K47");
        k47.Period.Should().Be("2026-12"); // the event's own period, verbatim
        k47.Dimensions.SkuId.Should().Be(sku);
        k47.Components["wape"].Should().Be(25m);
        k47.Components["bias"].Should().Be(25m);
        k47.Value.Should().Be(25m);
        k47.UpdateMode.Should().Be(KpiValue.Recorded);
    }

    [Fact]
    public async Task ForecastEvaluatedConsumer_ReplacesSaleActuals_OnSameKey()
    {
        // Documented behaviour of the landed code (not a judgement): the
        // sale consumer writes K47 actualQty (ADDITIVE) and the evaluation
        // writes K47 wape/bias (RECORDED, replace). On the same (K47,
        // period, SKU/store) key the evaluation's replace wins and the
        // actualQty component is gone — the value is still WAPE.
        var world = new World();
        var storeId = Guid.NewGuid();
        var sku = Guid.NewGuid();
        await world.SaleHandler().HandleAsync(
            SaleEvent(world.TenantId, storeId, Guid.NewGuid(), 330m, (sku, 1m)),
            CancellationToken.None);
        world.KpiValues.Items.Single(v => v.KpiId == "K47")
            .Components.Should().ContainKey("actualQty");

        await world.ForecastEvaluatedHandler().HandleAsync(
            new ForecastEvaluated(world.TenantId, Guid.NewGuid(), Guid.NewGuid(), sku, storeId,
                "2026-12", 25m, 25m, Day),
            CancellationToken.None);

        var k47 = world.KpiValues.Items.Single(v => v.KpiId == "K47");
        k47.Components.Should().NotContainKey("actualQty");
        k47.Components["wape"].Should().Be(25m);
        k47.Value.Should().Be(25m);
    }

    [Fact]
    public async Task JournalEntryPostedConsumer_RecordsMoneyInputs_ValueStaysNull()
    {
        var world = new World();

        var result = await world.JournalHandler().HandleAsync(
            new JournalEntryPosted(world.TenantId, Guid.NewGuid(), "MANUAL", null,
                5330m, 5330m, Day),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        foreach (var kpiId in new[] { "K06", "K07", "K39" })
        {
            var row = world.KpiValues.Items.Single(v => v.KpiId == kpiId);
            row.Period.Should().Be(MonthKey);
            row.Components["totalDebit"].Should().Be(5330m);
            row.Components["totalCredit"].Should().Be(5330m);
            row.Components["journalCount"].Should().Be(1m);
            row.Value.Should().BeNull(); // COGS/valuation is not computed here
        }
    }

    // -- world -------------------------------------------------------------

    private sealed class World
    {
        public Guid TenantId { get; } = Guid.NewGuid();
        public FakeUnitOfWork Uow { get; } = new();
        public RecordingOutboxWriter Outbox { get; } = new();
        public FakeInboxStore Inbox { get; } = new();

        public FakeKpiDefinitionRepository KpiDefinitions { get; } = new();
        public FakeReportDefinitionRepository ReportDefinitions { get; } = new();
        public FakeKpiValueRepository KpiValues { get; } = new();
        public FakeReportSnapshotRepository ReportSnapshots { get; } = new();
        public FakeDashboardRepository Dashboards { get; } = new();
        public FakeDashletRepository Dashlets { get; } = new();

        public KpiValueUpdater Updater => new(KpiValues, ReportSnapshots, ReportDefinitions);
        public DefinitionSeeder Seeder => new(KpiDefinitions, ReportDefinitions, Uow);
        public ITenantProvider Tenant => new FixedTenantProvider(TenantId);

        // -- seeds ---------------------------------------------------------

        public Dashboard SeedDashboard(string ownerType, string ownerId, Guid createdBy)
        {
            var dashboard = Dashboard.Create(TenantId, "D-" + Guid.NewGuid().ToString("N")[..6],
                ownerType, ownerId, false, createdBy).Value!;
            Dashboards.Seed(dashboard);
            return dashboard;
        }

        public Dashlet SeedDashlet(Guid dashboardId, string title, string[] kpiIds,
            string? reportId, Guid createdBy, DashletPosition? position = null)
        {
            var dashlet = Dashlet.Create(TenantId, dashboardId, title, Dashlet.KpiCard,
                kpiIds, reportId, KpiDimensions.Empty, null,
                position ?? new DashletPosition(0, 0, 1, 1), createdBy).Value!;
            Dashlets.Seed(dashlet);
            return dashlet;
        }

        public KpiValue SeedKpiValue(string kpiId, string period, KpiDimensions dimensions,
            IReadOnlyDictionary<string, decimal> components)
        {
            var value = KpiValue.Create(TenantId, kpiId, period, dimensions, KpiValue.Additive).Value!;
            foreach (var (name, amount) in components)
            {
                value.SetComponent(name, amount);
            }

            KpiValues.Seed(value);
            return value;
        }

        // -- handler factories -------------------------------------------

        public CreateDashboardCommandHandler CreateDashboardHandler() =>
            new(Dashboards, Uow, Outbox, Tenant);
        public UpdateDashboardCommandHandler UpdateDashboardHandler() =>
            new(Dashboards, Uow);
        public DeleteDashboardCommandHandler DeleteDashboardHandler() =>
            new(Dashboards, Dashlets, Uow);
        public GetDashboardByIdQueryHandler GetDashboardByIdHandler() =>
            new(Dashboards);
        public GetDashboardWithDashletsQueryHandler GetDashboardWithDashletsHandler() =>
            new(Dashboards, Dashlets);
        public ListDashboardsQueryHandler ListDashboardsHandler() =>
            new(Dashboards);

        public AddDashletCommandHandler AddDashletHandler() =>
            new(Dashboards, Dashlets, Uow, Outbox, Tenant);
        public UpdateDashletCommandHandler UpdateDashletHandler() =>
            new(Dashboards, Dashlets, Uow);
        public RemoveDashletCommandHandler RemoveDashletHandler() =>
            new(Dashboards, Dashlets, Uow);
        public ReorderDashletsCommandHandler ReorderDashletsHandler() =>
            new(Dashboards, Dashlets, Uow);

        public RecomputeReportCommandHandler RecomputeReportHandler() =>
            new(ReportDefinitions, KpiValues, ReportSnapshots, Uow, Outbox, Tenant);
        public GetReportSnapshotQueryHandler GetReportSnapshotHandler() =>
            new(ReportSnapshots);
        public ListReportSnapshotsQueryHandler ListReportSnapshotsHandler() =>
            new(ReportSnapshots);

        public GetKpiDefinitionQueryHandler GetKpiDefinitionHandler() =>
            new(KpiDefinitions, Seeder, Tenant);
        public ListKpiDefinitionsQueryHandler ListKpiDefinitionsHandler() =>
            new(KpiDefinitions, Seeder, Tenant);
        public GetReportDefinitionQueryHandler GetReportDefinitionHandler() =>
            new(ReportDefinitions, Seeder, Tenant);
        public ListReportDefinitionsQueryHandler ListReportDefinitionsHandler() =>
            new(ReportDefinitions, Seeder, Tenant);
        public GetKpiValueQueryHandler GetKpiValueHandler() => new(KpiValues);
        public ListKpiValuesQueryHandler ListKpiValuesHandler() => new(KpiValues);

        public PosSaleCompletedHandler SaleHandler() => new(Inbox, Updater, Uow);
        public PosSaleVoidedHandler VoidHandler() => new(Inbox, Updater, Uow);
        public PosDaySessionClosedHandler DayCloseHandler() => new(Inbox, Updater, Uow);
        public InventoryStockReceivedHandler StockReceivedHandler() =>
            new(Inbox, Updater, KpiValues, Uow);
        public InventoryStockAdjustedHandler StockAdjustedHandler() => new(Inbox, Updater, Uow);
        public ReturnsHandler ReturnsHandler() => new(Inbox, Updater, Uow);
        public OrdersHandler OrdersHandler() => new(Inbox, Updater, Uow);
        public GoodsReceivedHandler GoodsReceivedHandler() => new(Inbox, Updater, Uow);
        public InvoiceMatchHandler InvoiceMatchHandler() => new(Inbox, Updater, Uow);
        public LoyaltyPointsHandler LoyaltyHandler() => new(Inbox, Updater, Uow);
        public ForecastEvaluatedHandler ForecastEvaluatedHandler() => new(Inbox, Updater, Uow);
        public JournalEntryPostedHandler JournalHandler() => new(Inbox, Updater, Uow);
    }
}

/// <summary>
/// Generic in-memory stand-in for <see cref="IRepository{T}"/>.
/// Mirrors the Mongo behaviour the handlers rely on (REPORTING_DESIGN_SPEC.md
/// §5): there is no change tracker, so <see cref="Add"/> inserts
/// immediately, <see cref="Update"/> replaces immediately, and
/// <see cref="Remove"/> deletes immediately — unlike the EF services'
/// fake, nothing is staged until SaveChanges. ListAsync filters, orders
/// deterministically (CreatedAt, then Id) and pages. TenantId is NOT
/// stamped here — the repository base owns stamping in production.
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

    public void Seed(T entity)
    {
        _store.Add(entity);
    }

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

    public void Update(T entity)
    {
        var id = ReadId(entity);
        var index = _store.FindIndex(e => ReadId(e) == id);
        if (index >= 0)
        {
            _store[index] = entity;
        }
        else
        {
            _store.Add(entity);
        }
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

internal sealed class FakeKpiDefinitionRepository : InMemoryRepository<KpiDefinition>,
    IKpiDefinitionRepository
{
    public Task<KpiDefinition?> GetByKpiIdAsync(string kpiId, CancellationToken ct = default) =>
        Task.FromResult(Items.FirstOrDefault(d => d.KpiId == kpiId));
}

internal sealed class FakeReportDefinitionRepository : InMemoryRepository<ReportDefinition>,
    IReportDefinitionRepository
{
    public Task<ReportDefinition?> GetByReportIdAsync(string reportId, CancellationToken ct = default) =>
        Task.FromResult(Items.FirstOrDefault(d => d.ReportId == reportId));
}

internal sealed class FakeKpiValueRepository : InMemoryRepository<KpiValue>,
    IKpiValueRepository
{
    public Task<KpiValue?> GetByKeyAsync(string kpiId, string period, KpiDimensions dimensions,
        CancellationToken ct = default) =>
        Task.FromResult(Items.FirstOrDefault(v =>
            v.KpiId == kpiId && v.Period == period && v.Dimensions == dimensions));
}

internal sealed class FakeReportSnapshotRepository : InMemoryRepository<ReportSnapshot>,
    IReportSnapshotRepository
{
    public Task<ReportSnapshot?> GetByKeyAsync(string reportId, string period,
        KpiDimensions dimensions, CancellationToken ct = default) =>
        Task.FromResult(Items.FirstOrDefault(s =>
            s.ReportId == reportId && s.Period == period && s.Dimensions == dimensions));
}

internal sealed class FakeDashboardRepository : InMemoryRepository<Dashboard>,
    IDashboardRepository
{
}

internal sealed class FakeDashletRepository : InMemoryRepository<Dashlet>,
    IDashletRepository
{
    public Task<IReadOnlyList<Dashlet>> ListByDashboardAsync(Guid dashboardId,
        CancellationToken ct = default)
    {
        var items = Items.Where(d => d.DashboardId == dashboardId)
            .OrderBy(d => d.Position.Y)
            .ThenBy(d => d.Position.X)
            .ThenBy(d => d.Id)
            .ToList();
        return Task.FromResult<IReadOnlyList<Dashlet>>(items);
    }
}

internal sealed class FakeUnitOfWork : IUnitOfWork
{
    public int SaveChangesCalls { get; private set; }

    public Task<int> SaveChangesAsync(CancellationToken ct = default)
    {
        SaveChangesCalls++;
        return Task.FromResult(0); // Mongo has no change count to report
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

internal sealed class FakeInboxStore : IInboxStore
{
    public List<string> Recorded { get; } = new();

    public Task<bool> TryRecordAsync(string eventId, Guid tenantId, CancellationToken ct = default)
    {
        if (Recorded.Contains(eventId))
        {
            return Task.FromResult(false);
        }

        Recorded.Add(eventId);
        return Task.FromResult(true);
    }
}
