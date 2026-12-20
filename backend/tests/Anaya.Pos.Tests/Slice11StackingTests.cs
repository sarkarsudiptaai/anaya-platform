using Anaya.Pos.Domain;
using FluentAssertions;
using Xunit;

namespace Anaya.Pos.Tests;

/// <summary>Slice 11 POS facts: promotion/coupon stacking records every code
/// per line (S-E9.7) and tax comes from the shared TaxEngine (S-E9.6) with
/// Slice 6 totals preserved.</summary>
public sealed class Slice11StackingTests
{
    [Fact]
    public void StackedPromotions_AccumulateCodesAndRederiveTax()
    {
        var line = SaleLine.CreateAuthoritative(Guid.NewGuid(), Guid.NewGuid(), 1,
            1180m, 0, 18m, null, "8517", taxInclusive: true, interState: false,
            cessRate: 0, "SERVER_PACK", Guid.NewGuid(), 7, 1180m, null).Value!;
        line.TaxableValue.Should().Be(1000m);
        line.CgstAmount.Should().Be(90m);
        line.SgstAmount.Should().Be(90m);

        line.ApplyAdditionalDiscount(118m, "FEST10").IsSuccess.Should().BeTrue();
        line.ApplyAdditionalDiscount(53.10m, "SAVE50").IsSuccess.Should().BeTrue();
        line.PromotionCode.Should().Be("FEST10,SAVE50");
        // Net 1008.90 inclusive at 18% -> taxable 855.00, tax 153.90.
        line.TaxableValue.Should().Be(855m);
        line.TaxAmount.Should().Be(153.90m);
        line.LineTotal.Should().Be(1008.90m);
        // Re-applying the same code does not duplicate it.
        line.ApplyAdditionalDiscount(0m, "FEST10").IsSuccess.Should().BeTrue();
        line.PromotionCode.Should().Be("FEST10,SAVE50");
    }
}
