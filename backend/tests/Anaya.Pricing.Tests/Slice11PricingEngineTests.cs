using Anaya.Pricing.Domain;
using FluentAssertions;
using Xunit;

namespace Anaya.Pricing.Tests;

/// <summary>Slice 11 pricing rules engine facts (S-E9.7) incl. coupon stacking.</summary>
public sealed class Slice11PricingEngineTests
{
    private static PricingRule Rule(string code, string type, decimal value, int priority = 100,
        bool stackable = false, string? group = null, Guid? skuId = null, decimal? threshold = null,
        decimal? buy = null, decimal? get = null, string? coupon = null, IReadOnlyList<Guid>? bundle = null)
    {
        var rule = PricingRule.Create(code, code, type, priority, stackable, group, skuId, null, null,
            threshold, value, null, buy, get, bundle, coupon, null, null).Value!;
        rule.Activate();
        return rule;
    }

    [Fact]
    public void Quote_StackableRulesApplyToRemainingNet_WithExplain()
    {
        var sku = Guid.NewGuid();
        var lines = new[] { new QuoteLine(sku, null, 1, 1000m) };
        var rules = new[]
        {
            Rule("FEST10", "PERCENT_OFF", 10, priority: 1, stackable: true),
            Rule("EXTRA5", "PERCENT_OFF", 5, priority: 2, stackable: true),
        };
        var quote = PricingEngine.Quote(lines, rules, null, DateTimeOffset.UtcNow).Value!;
        quote.DiscountTotal.Should().Be(145m); // 100 + 5% of 900, never double-discount
        quote.NetTotal.Should().Be(855m);
        quote.Explain.Should().Contain("FEST10").And.Contain("EXTRA5");
        quote.Lines[0].AppliedRuleCodes.Should().Equal("FEST10", "EXTRA5");
    }

    [Fact]
    public void Quote_ExclusiveStopsStacking_AndGroupPicksFirst()
    {
        var sku = Guid.NewGuid();
        var lines = new[] { new QuoteLine(sku, null, 1, 1000m) };
        var exclusive = PricingEngine.Quote(lines, new[]
        {
            Rule("BIG20", "PERCENT_OFF", 20, priority: 1, stackable: false),
            Rule("EXTRA5", "PERCENT_OFF", 5, priority: 2, stackable: true),
        }, null, DateTimeOffset.UtcNow).Value!;
        exclusive.DiscountTotal.Should().Be(200m);
        exclusive.Trace.Single(t => t.RuleCode == "EXTRA5").Applied.Should().BeFalse();

        var grouped = PricingEngine.Quote(lines, new[]
        {
            Rule("A10", "PERCENT_OFF", 10, priority: 1, stackable: true, group: "FEST"),
            Rule("B15", "PERCENT_OFF", 15, priority: 2, stackable: true, group: "FEST"),
        }, null, DateTimeOffset.UtcNow).Value!;
        grouped.DiscountTotal.Should().Be(100m);
    }

    [Fact]
    public void Quote_CouponStackingRequiresCode_BogoAndThresholdAndBundle()
    {
        var sku = Guid.NewGuid(); var other = Guid.NewGuid();
        var lines = new[] { new QuoteLine(sku, null, 3, 100m), new QuoteLine(other, null, 1, 500m) };
        var coupon = Rule("SAVE50", "COUPON_FLAT", 50, priority: 3, stackable: true, coupon: "SAVE50");
        var noCoupon = PricingEngine.Quote(lines, new[] { coupon }, null, DateTimeOffset.UtcNow).Value!;
        noCoupon.DiscountTotal.Should().Be(0m);
        var withCoupon = PricingEngine.Quote(lines, new[]
        {
            Rule("BOGO", "BOGO", 1, priority: 1, stackable: true, skuId: sku, buy: 2, get: 1),
            coupon,
        }, new[] { "save50" }, DateTimeOffset.UtcNow).Value!;
        withCoupon.DiscountTotal.Should().Be(150m); // 1 free unit (100) + coupon 50 stacked

        var threshold = PricingEngine.Quote(lines, new[]
        {
            Rule("THR", "THRESHOLD", 100, priority: 1, stackable: true, threshold: 700m),
        }, null, DateTimeOffset.UtcNow).Value!;
        threshold.DiscountTotal.Should().Be(100m); // basket 800 >= 700

        var bundle = PricingEngine.Quote(lines, new[]
        {
            Rule("BND", "BUNDLE", 80, priority: 1, stackable: true, bundle: new[] { sku, other }),
        }, null, DateTimeOffset.UtcNow).Value!;
        bundle.DiscountTotal.Should().Be(80m); // one complete set
    }

    [Fact]
    public void Rule_ValidationRejectsBadShapes()
    {
        PricingRule.Create("X", "X", "BOGO", 1, false, null, null, null, null, null, 1, null,
            null, null, null, null, null, null).IsFailure.Should().BeTrue();
        PricingRule.Create("X", "X", "PERCENT_OFF", 1, false, null, null, null, null, null, 101, null,
            null, null, null, null, null, null).IsFailure.Should().BeTrue();
    }
}
