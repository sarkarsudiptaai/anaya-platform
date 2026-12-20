using Anaya.Reporting.Domain;
using FluentAssertions;
using Xunit;

namespace Anaya.Reporting.Tests;

/// <summary>Slice 13 named-KPI compute + freshness + exactly-once (S-E14.9–S-E14.12).</summary>
public sealed class Slice13Tests
{
    [Fact]
    public void NamedKpis_ComputeFromRealComponents()
    {
        KpiComputeEngine.Compute("K03", new Dictionary<string, decimal>
            { ["netSales"] = 110, ["priorNetSales"] = 100 }).Value.Should().Be(10m);
        KpiComputeEngine.Compute("K10", new Dictionary<string, decimal>
            { ["netSales"] = 5000, ["sellingAreaSqFt"] = 1000 }).Value.Should().Be(5m);
        KpiComputeEngine.Compute("K12", new Dictionary<string, decimal>
            { ["cogs"] = 600, ["avgInventoryValue"] = 300 }).Value.Should().Be(2m);
        KpiComputeEngine.Compute("K06", new Dictionary<string, decimal>
            { ["netSales"] = 1000, ["cogs"] = 700 }).Value.Should().Be(30m);
        KpiComputeEngine.Compute("K46", new Dictionary<string, decimal>
            { ["couponsRedeemed"] = 25, ["couponsIssued"] = 100 }).Value.Should().Be(25m);
        KpiComputeEngine.Compute("K50", new Dictionary<string, decimal>
            { ["outputTax"] = 180, ["inputTax"] = 100 }).Value.Should().Be(80m);
        KpiComputeEngine.Compute("K52", new Dictionary<string, decimal>
            { ["grossMargin"] = 300, ["avgInventoryValue"] = 600 }).Value.Should().Be(0.5m);
    }

    [Fact]
    public void MissingComponent_Named_NeverFaked()
    {
        var (value, missing) = KpiComputeEngine.Compute("K12",
            new Dictionary<string, decimal> { ["cogs"] = 600 });
        value.Should().BeNull();
        missing.Should().Contain("avgInventoryValue");
    }

    [Fact]
    public void SupplierScore_PublishedWeightsMustSum100()
    {
        KpiComputeEngine.SupplierScore(90, 80, 10, 5, (40, 30, 20, 10))
            .IsSuccess.Should().BeTrue();
        KpiComputeEngine.SupplierScore(90, 80, 10, 5, (40, 30, 20, 5))
            .IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Freshness_AndExactlyOnceDedupe()
    {
        var t = new DateTimeOffset(2026, 12, 20, 0, 0, 0, TimeSpan.Zero);
        SnapshotFreshnessEngine.IsStale(t, t.AddHours(25), 24).Should().BeTrue();
        SnapshotFreshnessEngine.IsStale(t, t.AddHours(2), 24).Should().BeFalse();
        ExactlyOnceEngine.Dedupe(new[] { "a", "b", "a", "a", "c" }, x => x)
            .Should().HaveCount(3);
    }

    [Fact]
    public void Schedule_IntentAdvances_NothingSent()
    {
        var s = ReportSchedule.Create("R01", ReportSchedule.Daily, "STORE_MANAGER",
            "EMAIL", DateTimeOffset.UtcNow.AddHours(-1)).Value!;
        s.IsDue(DateTimeOffset.UtcNow).Should().BeTrue();
        s.RecordIntentAndAdvance().Should().Be(ReportSchedule.PendingIntent);
        s.IsDue(DateTimeOffset.UtcNow).Should().BeFalse();
    }
}
