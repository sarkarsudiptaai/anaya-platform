using Anaya.Reporting.Domain;
using Anaya.Shared.Kernel;
using FluentAssertions;
using Xunit;

namespace Anaya.Reporting.Tests;

/// <summary>
/// Domain tests for the Reporting service: every document class's factory
/// (valid + each validation failure), the Id-fix proof (every factory
/// assigns a non-empty Guid — the Catalog v1 Guid.Empty outbox bug must
/// not recur), the KPI value update modes (ADDITIVE deltas sum, SNAPSHOT
/// replaces, RECORDED holds a null value until the missing input arrives),
/// the D8 derivation rules (KpiValueDerivation — no formula invented: a
/// value is derived only where the components present suffice, else it
/// stays null), the dashboard/dashlet lifecycles and ownership rules, the
/// report snapshot lifecycle, the dimension-overlap rule, and the period
/// keys (D8 granularity decides the key format).
/// </summary>
public sealed class DomainTests
{
    private static readonly Guid Tenant = Guid.NewGuid();

    // ------------------------------------------------------------------
    // KpiValue.
    // ------------------------------------------------------------------

    [Fact]
    public void KpiValue_Create_Valid_AssignsNonEmptyId()
    {
        var result = KpiValue.Create(Tenant, "K08", "2026-12-04",
            KpiDimensions.ForStore(Guid.NewGuid()), KpiValue.Additive);

        result.IsSuccess.Should().BeTrue();
        var value = result.Value!;
        value.Id.Should().NotBe(Guid.Empty);
        value.TenantId.Should().Be(Tenant);
        value.KpiId.Should().Be("K08");
        value.Period.Should().Be("2026-12-04");
        value.UpdateMode.Should().Be(KpiValue.Additive);
        value.Value.Should().BeNull();
        value.Components.Should().BeEmpty();
    }

    [Fact]
    public void KpiValue_Create_Invalid_ReturnsValidation()
    {
        KpiValue.Create(Guid.Empty, "K08", "2026-12-04", KpiDimensions.Empty, KpiValue.Additive)
            .IsFailure.Should().BeTrue();
        KpiValue.Create(Tenant, "", "2026-12-04", KpiDimensions.Empty, KpiValue.Additive)
            .IsFailure.Should().BeTrue();
        KpiValue.Create(Tenant, "K08", "", KpiDimensions.Empty, KpiValue.Additive)
            .IsFailure.Should().BeTrue();
        KpiValue.Create(Tenant, "K08", "2026-12-04", KpiDimensions.Empty, "WEEKLY")
            .IsFailure.Should().BeTrue();
    }

    [Fact]
    public void KpiValue_AddToComponent_SumsAndDerivesK08()
    {
        var value = KpiValue.Create(Tenant, "K08", "2026-12-04",
            KpiDimensions.ForStore(Guid.NewGuid()), KpiValue.Additive).Value!;

        // One bill of 330: value is still null (billCount missing).
        value.AddToComponent("netSales", 330m);
        value.Value.Should().BeNull();

        value.AddToComponent("billCount", 1m);
        value.Value.Should().Be(330m);

        // Second bill of 170: netSales 500 over 2 bills = 250.
        value.AddToComponent("netSales", 170m);
        value.AddToComponent("billCount", 1m);
        value.Components["netSales"].Should().Be(500m);
        value.Components["billCount"].Should().Be(2m);
        value.Value.Should().Be(250m);
    }

    [Fact]
    public void KpiValue_AddToComponent_NegativeDelta_Reverses()
    {
        var value = KpiValue.Create(Tenant, "K08", "2026-12-04",
            KpiDimensions.ForStore(Guid.NewGuid()), KpiValue.Additive).Value!;
        value.AddToComponent("netSales", 330m);
        value.AddToComponent("billCount", 1m);
        value.Value.Should().Be(330m);

        // The void reverses the same components (negative deltas).
        value.AddToComponent("netSales", -330m);
        value.AddToComponent("billCount", -1m);
        value.Components["netSales"].Should().Be(0m);
        value.Components["billCount"].Should().Be(0m);
        value.Value.Should().BeNull(); // divide by zero: no value, not an error
    }

    [Fact]
    public void KpiValue_SetComponent_ReplacesAndDerivesK47()
    {
        var value = KpiValue.Create(Tenant, "K47", "2026-12",
            KpiDimensions.ForSkuInStore(Guid.NewGuid(), Guid.NewGuid()), KpiValue.Recorded).Value!;

        // RECORDED: the caller states WAPE/Bias; the value IS the WAPE.
        value.SetComponent("wape", 25m);
        value.SetComponent("bias", 25m);
        value.Value.Should().Be(25m);
        value.Components["bias"].Should().Be(25m);
    }

    [Fact]
    public void KpiValue_SetComponent_ReplacesPreviousComponents()
    {
        var value = KpiValue.Create(Tenant, "K47", "2026-12",
            KpiDimensions.ForSkuInStore(Guid.NewGuid(), Guid.NewGuid()), KpiValue.Recorded).Value!;
        value.SetComponent("wape", 25m);
        value.SetComponent("bias", 25m);

        // A later evaluation for the same key replaces, never adds.
        value.SetComponent("wape", 10m);
        value.SetComponent("bias", -5m);
        value.Components["wape"].Should().Be(10m);
        value.Components["bias"].Should().Be(-5m);
        value.Value.Should().Be(10m);
    }

    [Fact]
    public void KpiValue_AddSeenKey_FirstTimeTrue_SecondTimeFalse()
    {
        var value = KpiValue.Create(Tenant, "K43", "2026-12",
            KpiDimensions.Empty, KpiValue.Additive).Value!;

        value.AddSeenKey("customer-1").Should().BeTrue();
        value.AddSeenKey("customer-1").Should().BeFalse();
        value.AddSeenKey("customer-2").Should().BeTrue();
        value.SeenKeys.Should().HaveCount(2);
    }

    [Fact]
    public void KpiValue_StampEvent_RecordsLastEventId()
    {
        var value = KpiValue.Create(Tenant, "K01", "2026-12-04",
            KpiDimensions.Empty, KpiValue.Additive).Value!;

        value.StampEvent("PosSaleCompleted:abc");
        value.LastEventId.Should().Be("PosSaleCompleted:abc");
    }

    // ------------------------------------------------------------------
    // KpiValueDerivation (D8 formulas, nothing invented).
    // ------------------------------------------------------------------

    [Fact]
    public void Derivation_K01_K02_K04_ValueIsNetSales()
    {
        var c = new Dictionary<string, decimal> { ["netSales"] = 18450m };
        KpiValueDerivation.Derive("K01", c).Should().Be(18450m);
        KpiValueDerivation.Derive("K02", c).Should().Be(18450m);
        KpiValueDerivation.Derive("K04", c).Should().Be(18450m);
        KpiValueDerivation.Derive("K01", new Dictionary<string, decimal>()).Should().BeNull();
    }

    [Fact]
    public void Derivation_K05_ValueIsUnitsSold()
    {
        KpiValueDerivation.Derive("K05", new Dictionary<string, decimal> { ["unitsSold"] = 42m })
            .Should().Be(42m);
    }

    [Fact]
    public void Derivation_K08_K09_DivideByBills()
    {
        var c = new Dictionary<string, decimal> { ["netSales"] = 18450m, ["billCount"] = 62m };
        KpiValueDerivation.Derive("K08", c).Should().BeApproximately(18450m / 62m, 0.001m);
        var u = new Dictionary<string, decimal> { ["unitsSold"] = 124m, ["billCount"] = 62m };
        KpiValueDerivation.Derive("K09", u).Should().Be(2m);
        // Missing denominator or zero bills: null, never an exception.
        KpiValueDerivation.Derive("K08", new Dictionary<string, decimal> { ["netSales"] = 100m })
            .Should().BeNull();
        KpiValueDerivation.Derive("K08", new Dictionary<string, decimal>
            { ["netSales"] = 100m, ["billCount"] = 0m }).Should().BeNull();
    }

    [Fact]
    public void Derivation_K13_DividesOnHandByAvgDailySold()
    {
        var c = new Dictionary<string, decimal> { ["onHandQty"] = 28m, ["avgDailyQtySold"] = 2m };
        KpiValueDerivation.Derive("K13", c).Should().Be(14m);
        KpiValueDerivation.Derive("K13", new Dictionary<string, decimal>
            { ["qtyReceived"] = 28m, ["avgDailyQtySold"] = 2m }).Should().BeNull();
    }

    [Fact]
    public void Derivation_K24_ValueIsPriceVariance()
    {
        KpiValueDerivation.Derive("K24", new Dictionary<string, decimal> { ["priceVariance"] = 75m })
            .Should().Be(75m);
        // A mismatch's variance is a different component and never feeds K24.
        KpiValueDerivation.Derive("K24", new Dictionary<string, decimal> { ["mismatchVariance"] = 75m })
            .Should().BeNull();
    }

    [Fact]
    public void Derivation_K26_ExceptionRate_Percent()
    {
        var c = new Dictionary<string, decimal> { ["mismatchCount"] = 1m, ["processedCount"] = 4m };
        KpiValueDerivation.Derive("K26", c).Should().Be(25m);
        KpiValueDerivation.Derive("K26", new Dictionary<string, decimal> { ["matchedCount"] = 3m })
            .Should().BeNull();
    }

    [Fact]
    public void Derivation_K47_ValueIsWape_BiasRidesAlong()
    {
        var c = new Dictionary<string, decimal> { ["wape"] = 25m, ["bias"] = 25m };
        KpiValueDerivation.Derive("K47", c).Should().Be(25m);
        KpiValueDerivation.Derive("K47", new Dictionary<string, decimal> { ["actualQty"] = 96m })
            .Should().BeNull();
    }

    [Fact]
    public void Derivation_UnknownKpi_ReturnsNull_NeverInvents()
    {
        KpiValueDerivation.Derive("K06", new Dictionary<string, decimal>
            { ["totalDebit"] = 1000m, ["totalCredit"] = 900m }).Should().BeNull();
        KpiValueDerivation.Derive("K99", new Dictionary<string, decimal> { ["x"] = 1m })
            .Should().BeNull();
    }

    // ------------------------------------------------------------------
    // Definitions (the D8 catalog as data).
    // ------------------------------------------------------------------

    [Fact]
    public void KpiDefinition_Create_Valid_AssignsNonEmptyId()
    {
        var result = KpiDefinition.Create(Tenant, "K08", "Sales & Margin",
            "Average Bill Value (Ticket Size)", "Average Bill Value = Net Sales ÷ completed bills",
            "Net Sales ÷ completed bills", "Store / Cashier / Channel × Day", "Daily", null, null);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Id.Should().NotBe(Guid.Empty);
        result.Value.KpiId.Should().Be("K08");
        result.Value.Owner.Should().BeNull(); // D8 carries no owner — TO CONFIRM, not guessed
        result.Value.Priority.Should().BeNull();
    }

    [Fact]
    public void KpiDefinition_Create_Invalid_ReturnsValidation()
    {
        KpiDefinition.Create(Guid.Empty, "K08", "D", "N", "Def", "F", "G", "R", null, null)
            .IsFailure.Should().BeTrue();
        KpiDefinition.Create(Tenant, "", "D", "N", "Def", "F", "G", "R", null, null)
            .IsFailure.Should().BeTrue();
        KpiDefinition.Create(Tenant, "K08", "D", "", "Def", "F", "G", "R", null, null)
            .IsFailure.Should().BeTrue();
        KpiDefinition.Create(Tenant, "K08", "D", "N", "Def", "", "G", "R", null, null)
            .IsFailure.Should().BeTrue();
    }

    [Fact]
    public void ReportDefinition_Create_Valid_AssignsNonEmptyId()
    {
        var result = ReportDefinition.Create(Tenant, "R01", "Daily Sales Report", null,
            new[] { "K01", "K02", "K06", "K08", "K09", "K36" }, "Store × Day",
            "Daily at close", "Store Mgr");

        result.IsSuccess.Should().BeTrue();
        result.Value!.Id.Should().NotBe(Guid.Empty);
        result.Value.ReportId.Should().Be("R01");
        result.Value.KpiIds.Should().HaveCount(6);
        result.Value.Purpose.Should().BeNull(); // D8 carries no purpose — TO CONFIRM
    }

    [Fact]
    public void ReportDefinition_Create_Invalid_ReturnsValidation()
    {
        ReportDefinition.Create(Guid.Empty, "R01", "N", null, new[] { "K01" }, "G", "R", "O")
            .IsFailure.Should().BeTrue();
        ReportDefinition.Create(Tenant, "", "N", null, new[] { "K01" }, "G", "R", "O")
            .IsFailure.Should().BeTrue();
        ReportDefinition.Create(Tenant, "R01", "", null, new[] { "K01" }, "G", "R", "O")
            .IsFailure.Should().BeTrue();
        ReportDefinition.Create(Tenant, "R01", "N", null, Array.Empty<string>(), "G", "R", "O")
            .IsFailure.Should().BeTrue();
    }

    // ------------------------------------------------------------------
    // Dashboards.
    // ------------------------------------------------------------------

    [Fact]
    public void Dashboard_Create_Valid_AssignsNonEmptyId()
    {
        var result = Dashboard.Create(Tenant, "Store morning", Dashboard.Role,
            "STORE_MANAGER", true, Guid.NewGuid());

        result.IsSuccess.Should().BeTrue();
        result.Value!.Id.Should().NotBe(Guid.Empty);
        result.Value.IsDefault.Should().BeTrue();
    }

    [Fact]
    public void Dashboard_Create_Invalid_ReturnsValidation()
    {
        Dashboard.Create(Guid.Empty, "N", Dashboard.Role, "R", false, null)
            .IsFailure.Should().BeTrue();
        Dashboard.Create(Tenant, "", Dashboard.Role, "R", false, null)
            .IsFailure.Should().BeTrue();
        Dashboard.Create(Tenant, "N", "TEAM", "R", false, null)
            .IsFailure.Should().BeTrue();
        Dashboard.Create(Tenant, "N", Dashboard.Role, "", false, null)
            .IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Dashboard_Update_RenamesAndTogglesDefault()
    {
        var dashboard = Dashboard.Create(Tenant, "Old", Dashboard.User, "user-1", false, Guid.NewGuid()).Value!;

        var updated = dashboard.Update("New", true);

        updated.IsSuccess.Should().BeTrue();
        dashboard.Name.Should().Be("New");
        dashboard.IsDefault.Should().BeTrue();
        dashboard.Update("", true).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Dashboard_MayManage_RoleDashboard_Anyone_UserDashboard_CreatorOnly()
    {
        var creator = Guid.NewGuid();
        var other = Guid.NewGuid();
        var role = Dashboard.Create(Tenant, "R", Dashboard.Role, "STORE_MANAGER", false, creator).Value!;
        var personal = Dashboard.Create(Tenant, "P", Dashboard.User, "user-1", false, creator).Value!;

        role.MayManage(other).Should().BeTrue();
        personal.MayManage(creator).Should().BeTrue();
        personal.MayManage(other).Should().BeFalse();
    }

    // ------------------------------------------------------------------
    // Dashlets.
    // ------------------------------------------------------------------

    private static Dashlet ValidDashlet() => Dashlet.Create(Tenant, Guid.NewGuid(), "Sales today",
        Dashlet.KpiCard, new[] { "K01", "K08" }, null, KpiDimensions.Empty, null,
        new DashletPosition(0, 0, 2, 1), Guid.NewGuid()).Value!;

    [Fact]
    public void Dashlet_Create_Valid_AssignsNonEmptyId()
    {
        var dashlet = ValidDashlet();

        dashlet.Id.Should().NotBe(Guid.Empty);
        dashlet.ChartType.Should().Be(Dashlet.KpiCard);
        dashlet.KpiIds.Should().ContainInOrder("K01", "K08");
        dashlet.ReportId.Should().BeNull();
    }

    [Fact]
    public void Dashlet_Create_ReportSource_Valid()
    {
        var result = Dashlet.Create(Tenant, Guid.NewGuid(), "Daily sales",
            Dashlet.Table, Array.Empty<string>(), "R01", KpiDimensions.Empty, null,
            new DashletPosition(0, 0, 2, 1), Guid.NewGuid());

        result.IsSuccess.Should().BeTrue();
        result.Value!.ReportId.Should().Be("R01");
    }

    [Fact]
    public void Dashlet_Create_BothSourcesOrNeither_ReturnsValidation()
    {
        Dashlet.Create(Tenant, Guid.NewGuid(), "T", Dashlet.KpiCard,
            new[] { "K01" }, "R01", KpiDimensions.Empty, null,
            new DashletPosition(0, 0, 1, 1), null).IsFailure.Should().BeTrue();
        Dashlet.Create(Tenant, Guid.NewGuid(), "T", Dashlet.KpiCard,
            Array.Empty<string>(), null, KpiDimensions.Empty, null,
            new DashletPosition(0, 0, 1, 1), null).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Dashlet_Create_Invalid_ReturnsValidation()
    {
        Dashlet.Create(Guid.Empty, Guid.NewGuid(), "T", Dashlet.KpiCard,
            new[] { "K01" }, null, KpiDimensions.Empty, null,
            new DashletPosition(0, 0, 1, 1), null).IsFailure.Should().BeTrue();
        Dashlet.Create(Tenant, Guid.Empty, "T", Dashlet.KpiCard,
            new[] { "K01" }, null, KpiDimensions.Empty, null,
            new DashletPosition(0, 0, 1, 1), null).IsFailure.Should().BeTrue();
        Dashlet.Create(Tenant, Guid.NewGuid(), "", Dashlet.KpiCard,
            new[] { "K01" }, null, KpiDimensions.Empty, null,
            new DashletPosition(0, 0, 1, 1), null).IsFailure.Should().BeTrue();
        Dashlet.Create(Tenant, Guid.NewGuid(), "T", "SCATTER",
            new[] { "K01" }, null, KpiDimensions.Empty, null,
            new DashletPosition(0, 0, 1, 1), null).IsFailure.Should().BeTrue();
        Dashlet.Create(Tenant, Guid.NewGuid(), "T", Dashlet.KpiCard,
            new[] { "K01" }, null, KpiDimensions.Empty, null,
            new DashletPosition(-1, 0, 1, 1), null).IsFailure.Should().BeTrue();
        Dashlet.Create(Tenant, Guid.NewGuid(), "T", Dashlet.KpiCard,
            new[] { "K01" }, null, KpiDimensions.Empty, null,
            new DashletPosition(0, 0, 0, 1), null).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Dashlet_Update_ReplacesContent()
    {
        var dashlet = ValidDashlet();

        var updated = dashlet.Update("Sales chart", Dashlet.Line, new[] { "K02" }, null,
            KpiDimensions.Empty, "{\"store\":\"main\"}", new DashletPosition(1, 0, 2, 2));

        updated.IsSuccess.Should().BeTrue();
        dashlet.Title.Should().Be("Sales chart");
        dashlet.ChartType.Should().Be(Dashlet.Line);
        dashlet.Filters.Should().Be("{\"store\":\"main\"}");
        dashlet.Update("X", Dashlet.KpiCard, new[] { "K01" }, "R01",
            KpiDimensions.Empty, null, new DashletPosition(0, 0, 1, 1)).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Dashlet_Move_ChangesPosition()
    {
        var dashlet = ValidDashlet();

        var moved = dashlet.Move(new DashletPosition(0, 3, 2, 1));

        moved.IsSuccess.Should().BeTrue();
        dashlet.Position.Y.Should().Be(3);
        dashlet.Move(new DashletPosition(0, -1, 1, 1)).IsFailure.Should().BeTrue();
    }

    // ------------------------------------------------------------------
    // Report snapshots.
    // ------------------------------------------------------------------

    [Fact]
    public void ReportSnapshot_Create_Valid_AssignsNonEmptyId_IsCurrent()
    {
        var values = new Dictionary<string, decimal?> { ["K01"] = 18450m, ["K08"] = 297.58m };

        var result = ReportSnapshot.Create(Tenant, "R01", "2026-12-04",
            KpiDimensions.ForStore(Guid.NewGuid()), values, DateTimeOffset.UtcNow);

        result.IsSuccess.Should().BeTrue();
        var snapshot = result.Value!;
        snapshot.Id.Should().NotBe(Guid.Empty);
        snapshot.Status.Should().Be(ReportSnapshot.Current);
        snapshot.Values["K01"].Should().Be(18450m);
    }

    [Fact]
    public void ReportSnapshot_Create_Invalid_ReturnsValidation()
    {
        ReportSnapshot.Create(Guid.Empty, "R01", "2026-12-04", KpiDimensions.Empty,
            new Dictionary<string, decimal?>(), DateTimeOffset.UtcNow).IsFailure.Should().BeTrue();
        ReportSnapshot.Create(Tenant, "", "2026-12-04", KpiDimensions.Empty,
            new Dictionary<string, decimal?>(), DateTimeOffset.UtcNow).IsFailure.Should().BeTrue();
        ReportSnapshot.Create(Tenant, "R01", "", KpiDimensions.Empty,
            new Dictionary<string, decimal?>(), DateTimeOffset.UtcNow).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void ReportSnapshot_MarkStale_And_Refresh()
    {
        var snapshot = ReportSnapshot.Create(Tenant, "R01", "2026-12-04", KpiDimensions.Empty,
            new Dictionary<string, decimal?> { ["K01"] = 100m }, DateTimeOffset.UtcNow).Value!;

        snapshot.MarkStale();
        snapshot.Status.Should().Be(ReportSnapshot.Stale);

        var refreshedAt = DateTimeOffset.UtcNow;
        snapshot.Refresh(new Dictionary<string, decimal?> { ["K01"] = 200m }, refreshedAt);
        snapshot.Status.Should().Be(ReportSnapshot.Current);
        snapshot.Values["K01"].Should().Be(200m);
        snapshot.ComputedAt.Should().Be(refreshedAt);
    }

    // ------------------------------------------------------------------
    // Dimensions + period keys.
    // ------------------------------------------------------------------

    [Fact]
    public void KpiDimensions_Overlaps_SubsetOverlaps_ContradictionDoesNot()
    {
        var store = Guid.NewGuid();
        var otherStore = Guid.NewGuid();
        var tenantWide = KpiDimensions.Empty;
        var forStore = KpiDimensions.ForStore(store);
        var forOtherStore = KpiDimensions.ForStore(otherStore);

        tenantWide.Overlaps(forStore).Should().BeTrue();
        forStore.Overlaps(tenantWide).Should().BeTrue();
        forStore.Overlaps(forStore).Should().BeTrue();
        forStore.Overlaps(forOtherStore).Should().BeFalse();
        KpiDimensions.ForSkuInStore(Guid.NewGuid(), store).Overlaps(forStore).Should().BeTrue();
    }

    [Fact]
    public void PeriodKeys_DayMonthWeek_Formats()
    {
        var at = new DateTimeOffset(2026, 12, 4, 10, 30, 0, TimeSpan.Zero); // a Friday

        PeriodKeys.Day(at).Should().Be("2026-12-04");
        PeriodKeys.Month(at).Should().Be("2026-12");
        PeriodKeys.Week(at).Should().Be("2026-W49");
    }

    [Fact]
    public void PeriodKeys_ForKpi_RoutesByD8Granularity()
    {
        var at = new DateTimeOffset(2026, 12, 4, 10, 30, 0, TimeSpan.Zero);

        PeriodKeys.ForKpi("K01", at).Should().Be("2026-12-04"); // daily
        PeriodKeys.ForKpi("K05", at).Should().Be("2026-W49"); // weekly
        PeriodKeys.ForKpi("K24", at).Should().Be("2026-12"); // monthly
        PeriodKeys.ForKpi("K47", at).Should().Be("2026-12-04"); // daily by default; K47 never calls this
    }

    [Fact]
    public void PeriodKeys_TrailingDays_Returns28EndingOnDay()
    {
        var at = new DateTimeOffset(2026, 12, 4, 10, 30, 0, TimeSpan.Zero);

        var days = PeriodKeys.TrailingDays(at, 28);

        days.Should().HaveCount(28);
        days.First().Should().Be("2026-11-07");
        days.Last().Should().Be("2026-12-04");
    }
}
