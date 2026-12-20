using Anaya.Production.Domain;
using FluentAssertions;
using Xunit;

namespace Anaya.Production.Tests;

/// <summary>Slice 13 Production completion (S-E16.1–S-E16.4).</summary>
public sealed class Slice13Tests
{
    [Fact]
    public void Mrp_MultiLevelExplosion_ScrapAndNetting()
    {
        var fg = Guid.NewGuid(); var sub = Guid.NewGuid(); var raw = Guid.NewGuid();
        var edges = new[]
        {
            new BomEdge(fg, sub, 2m, 0m),
            new BomEdge(sub, raw, 3m, 10m), // 10% scrap inflates gross
        };
        var r = MrpEngine.Explode(fg, 10, edges,
            new Dictionary<Guid, decimal> { [raw] = 20m });
        r.IsSuccess.Should().BeTrue();
        r.Value!.Single(x => x.SkuId == sub).GrossQty.Should().Be(20m);
        var rawReq = r.Value!.Single(x => x.SkuId == raw);
        rawReq.GrossQty.Should().Be(66.6667m); // 20×3/0.9
        rawReq.NetQty.Should().Be(46.6667m);
    }

    [Fact]
    public void Mrp_CycleRefused()
    {
        var a = Guid.NewGuid(); var b = Guid.NewGuid();
        MrpEngine.Explode(a, 1, new[] { new BomEdge(a, b, 1, 0), new BomEdge(b, a, 1, 0) })
            .IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Routing_WipProgressCompletesAtPlannedQty()
    {
        var op = RoutingOperation.Create(Guid.NewGuid(), 1, Guid.NewGuid(), "Cut", 2m).Value!;
        op.RecordProgress(40, 5, 100).IsSuccess.Should().BeTrue();
        op.Status.Should().Be(RoutingOperation.InProgress);
        op.RecordProgress(55, 0, 100).IsSuccess.Should().BeTrue();
        op.Status.Should().Be(RoutingOperation.Completed);
    }

    [Fact]
    public void Capacity_OverloadFlagged()
    {
        var load = CapacityEngine.Load(Guid.NewGuid(), 1000, 10m, 0, 1);
        load.Overloaded.Should().BeTrue(); // 10000 min vs 480
    }

    [Fact]
    public void SubcontractLeg_IssueNeedsChallan()
    {
        SubcontractLeg.Create(Guid.NewGuid(), SubcontractLeg.MaterialIssue,
            Guid.NewGuid(), Guid.NewGuid(), 10, null, null, null)
            .IsFailure.Should().BeTrue();
        SubcontractLeg.Create(Guid.NewGuid(), SubcontractLeg.MaterialIssue,
            Guid.NewGuid(), Guid.NewGuid(), 10, "CH-1", 500, 5)
            .IsSuccess.Should().BeTrue();
    }

    [Fact]
    public void CostVariance_StandardVsActual_UnitCost()
    {
        var r = CostVarianceEngine.Compute((1000, 500, 200), (1100, 450, 200), 100);
        r.IsSuccess.Should().BeTrue();
        r.Value!.Variance.Should().Be(50m);
        r.Value.UnitCostActual.Should().Be(17.5m);
    }
}
