using Anaya.Planning.Domain;
using FluentAssertions;
using Xunit;

namespace Anaya.Planning.Tests;

/// <summary>Slice 13 deterministic planning engines (S-E14.1–S-E14.4).</summary>
public sealed class Slice13Tests
{
    private static List<DemandPoint> History(params decimal[] qty) =>
        qty.Select((q, i) => new DemandPoint($"2026-{i + 1:D2}", q)).ToList();

    [Fact]
    public void MovingAverage_AndSeasonalFactor()
    {
        var r = ForecastEngine.Forecast(History(10, 20, 30),
            new ForecastParameters(ForecastParameters.MovingAverage, 3, SeasonalFactor: 1.5m), 2);
        r.IsSuccess.Should().BeTrue();
        r.Value![0].ForecastQty.Should().Be(30m); // mean 20 × 1.5
    }

    [Fact]
    public void WeightedAverage_NewestHeaviest()
    {
        var r = ForecastEngine.Forecast(History(10, 20, 30),
            new ForecastParameters(ForecastParameters.WeightedMovingAverage, 3), 1);
        r.Value![0].ForecastQty.Should().Be(23.3333m); // (10+40+90)/6
    }

    [Fact]
    public void ExponentialSmoothing_AndTrend()
    {
        var ses = ForecastEngine.Forecast(History(10, 20),
            new ForecastParameters(ForecastParameters.ExponentialSmoothing, Alpha: 0.5m), 1);
        ses.Value![0].ForecastQty.Should().Be(15m);
        var trend = ForecastEngine.Forecast(History(10, 20, 30),
            new ForecastParameters(ForecastParameters.LinearTrend), 1);
        trend.Value![0].ForecastQty.Should().Be(40m);
    }

    [Fact]
    public void Forecast_NoActuals_Refused_NeverInvented()
    {
        ForecastEngine.Forecast(new List<DemandPoint>(),
            new ForecastParameters(ForecastParameters.MovingAverage), 1)
            .IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Accuracy_WapeAndBias()
    {
        var (wape, bias) = ForecastEngine.Accuracy(new[] { (90m, 100m), (110m, 100m) });
        wape.Should().Be(10m);
        bias.Should().Be(0m);
    }

    [Fact]
    public void DemandActual_ReturnsNetNegative()
    {
        var r = DemandActual.Create(Guid.NewGuid(), Guid.NewGuid(), "2026-12",
            DemandActual.Returns, 5, "RET-1");
        r.Value!.Qty.Should().Be(-5m);
    }

    [Fact]
    public void Calendar_CodeMustMatchGranularity()
    {
        PlanningCalendarPeriod.Create("2026-12", "MONTH",
            new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31)).IsSuccess.Should().BeTrue();
        PlanningCalendarPeriod.Create("Dec", "MONTH",
            new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31)).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Otb_BlockRefuses_WarnAllowsFlagged()
    {
        OtbEngine.Check(1000, 800, 100, 200, OtbCommitment.Block).Allowed.Should().BeFalse();
        var warn = OtbEngine.Check(1000, 800, 100, 200, OtbCommitment.Warn);
        warn.Allowed.Should().BeTrue();
        warn.Decision.Should().Be("WARN_OVER_BUDGET");
    }

    [Fact]
    public void Replenishment_ForecastLeadSafetyNetOfAtpAndTransit_PackRounded()
    {
        var r = ReplenishmentQuantityEngine.Compute(10, 2, 5, 8, 2, 0, 100, 6);
        r.Triggered.Should().BeTrue();
        r.SuggestedQty.Should().Be(18m); // need 15 → pack 6 → 18
        ReplenishmentQuantityEngine.Compute(10, 1, 0, 50, 0, 0, 100, 1)
            .Triggered.Should().BeFalse();
    }

    [Fact]
    public void AssortmentAllocation_DelistedGetsNothing_TotalConserved()
    {
        var a = Guid.NewGuid(); var b = Guid.NewGuid(); var c = Guid.NewGuid();
        var result = AssortmentAllocationEngine.Allocate(100,
            new[] { (a, true, 1m), (b, true, 3m), (c, false, 10m) });
        result.Sum(x => x.Qty).Should().Be(100m);
        result.Single(x => x.StoreId == c).Qty.Should().Be(0m);
    }
}
