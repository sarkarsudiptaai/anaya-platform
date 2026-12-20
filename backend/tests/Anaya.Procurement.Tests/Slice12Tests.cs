using Anaya.Procurement.Domain;
using FluentAssertions;
using Xunit;

namespace Anaya.Procurement.Tests;

/// <summary>Slice 12 supplier terms + configurable 3-way tolerance (S-E10.14).</summary>
public sealed class Slice12Tests
{
    [Fact]
    public void Tolerance_Amount_Or_Percent()
    {
        var cfg = MatchToleranceConfig.Create(50m, 1m, 10m).Value!;
        cfg.WithinTolerance(50m, 10000m).Should().BeTrue(); // amount
        cfg.WithinTolerance(90m, 10000m).Should().BeTrue(); // 1% of 10000 = 100
        cfg.WithinTolerance(150m, 10000m).Should().BeFalse();
        cfg.WithinTolerance(-40m, 10000m).Should().BeTrue();
        MatchToleranceConfig.Create(-1m, 0m, 0m).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void ThreeWayMatch_WithinTolerance_AutoMatches_KeepsVariance()
    {
        var match = ThreeWayMatch.Create(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
            40m, withinTolerance: true, toleranceApplied: 50m).Value!;
        match.Status.Should().Be(ThreeWayMatch.Matched);
        match.AutoMatched.Should().BeTrue();
        match.VarianceAmount.Should().Be(40m);
        match.ToleranceApplied.Should().Be(50m);

        var mismatch = ThreeWayMatch.Create(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
            500m).Value!;
        mismatch.Status.Should().Be(ThreeWayMatch.Mismatch);
        mismatch.AutoMatched.Should().BeFalse();
    }

    [Fact]
    public void SupplierTerms_And_PriceTerm_Validation()
    {
        var supplier = Supplier.Create("SUP1", "Acme", null, null, null).Value!;
        supplier.SetTerms(7, 100m, 4.5m, 30).IsSuccess.Should().BeTrue();
        supplier.LeadTimeDays.Should().Be(7);
        supplier.SetTerms(-1, null, null, null).IsFailure.Should().BeTrue();
        supplier.SetTerms(null, null, 6m, null).IsFailure.Should().BeTrue();

        var term = SupplierPriceTerm.Create(supplier.Id, Guid.NewGuid(), 250m, 10m, 5,
            new DateOnly(2026, 4, 1), new DateOnly(2027, 3, 31)).Value!;
        term.IsEffectiveOn(new DateOnly(2026, 12, 20)).Should().BeTrue();
        term.IsEffectiveOn(new DateOnly(2027, 4, 1)).Should().BeFalse();
        SupplierPriceTerm.Create(supplier.Id, Guid.NewGuid(), 0m, null, null,
            new DateOnly(2026, 4, 1), null).IsFailure.Should().BeTrue();
    }
}
