using Anaya.Pricing.Domain;
using FluentAssertions;
using Xunit;

namespace Anaya.Pricing.Tests;

/// <summary>Pure unit tests for the Pricing domain factories and state machines. No database needed.</summary>
public sealed class PricingDomainTests
{
    [Fact]
    public void PriceList_Create_StoreScopeWithoutStore_FailsValidation()
    {
        var result = PriceList.Create("STORE-1", "Store list", "STORE", null, "INR", null, null);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public void PriceList_Create_Central_SucceedsAsDraft()
    {
        var result = PriceList.Create("CENTRAL-1", "Central list", "CENTRAL", null, "INR", null, null);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be("DRAFT");
        result.Value!.Currency.Should().Be("INR");
    }

    [Fact]
    public void PriceList_Activate_Archived_FailsValidation()
    {
        var list = PriceList.Create("CENTRAL-1", "Central list", "CENTRAL", null, "INR", null, null).Value!;
        list.Archive();

        list.Activate().IsFailure.Should().BeTrue();
    }

    [Fact]
    public void PriceListItem_Create_SellingAboveMrp_FailsValidation()
    {
        var result = PriceListItem.Create(Guid.NewGuid(), Guid.NewGuid(), 100m, 120m,
            new DateOnly(2026, 11, 21), null);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public void PriceListItem_IsValidOn_RespectsValidTo()
    {
        var item = PriceListItem.Create(Guid.NewGuid(), Guid.NewGuid(), 100m, 90m,
            new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30)).Value!;

        item.IsValidOn(new DateOnly(2026, 11, 30)).Should().BeTrue();
        item.IsValidOn(new DateOnly(2026, 12, 1)).Should().BeFalse();
    }

    [Fact]
    public void DiscountRule_PercentOver100_FailsValidation()
    {
        var result = DiscountRule.Create("D10", "Ten percent", "PERCENT", 101m, null, null, null);

        result.IsFailure.Should().BeTrue();
    }

    [Fact]
    public void DiscountRule_DiscountOn_RespectsCap()
    {
        var rule = DiscountRule.Create("D20", "Twenty percent", "PERCENT", 20m, 15m, null, null).Value!;

        // 20% of 100 is 20, capped at 15.
        rule.DiscountOn(100m).Should().Be(15m);
        rule.DiscountOn(50m).Should().Be(10m);
    }

    [Fact]
    public void PriceChangeRequest_Approve_WhenMarginFailed_IsBlocked()
    {
        var request = PriceChangeRequest.Create(Guid.NewGuid(), 100m, 90m, "Clearance", null, false).Value!;
        request.Submit();

        var approved = request.Approve(Guid.NewGuid(), null);

        approved.IsFailure.Should().BeTrue();
        request.Status.Should().Be(PriceChangeRequest.PendingApproval);
    }

    [Fact]
    public void PriceChangeRequest_FullFlow_SubmitApproveApply()
    {
        var request = PriceChangeRequest.Create(Guid.NewGuid(), 100m, 90m, "Clearance", null, null).Value!;

        request.Status.Should().Be(PriceChangeRequest.Draft);
        request.Submit().IsSuccess.Should().BeTrue();
        request.Approve(Guid.NewGuid(), true).IsSuccess.Should().BeTrue();
        request.Apply().IsSuccess.Should().BeTrue();
        request.Status.Should().Be(PriceChangeRequest.Applied);
    }

    [Fact]
    public void PriceChangeRequest_Apply_BeforeApproval_FailsValidation()
    {
        var request = PriceChangeRequest.Create(Guid.NewGuid(), 100m, 90m, "Clearance", null, null).Value!;
        request.Submit();

        request.Apply().IsFailure.Should().BeTrue();
    }

    [Fact]
    public void EffectivePriceCalculator_PicksLargestDiscount()
    {
        var (discount, finalPrice, code) = Application.EffectivePriceCalculator.Calculate(200m,
            new List<(string, decimal)> { ("PROMO10", 20m), ("PROMO25", 50m) });

        discount.Should().Be(50m);
        finalPrice.Should().Be(150m);
        code.Should().Be("PROMO25");
    }

    [Fact]
    public void EffectivePriceCalculator_NoPromotions_ReturnsSellingPrice()
    {
        var (discount, finalPrice, code) = Application.EffectivePriceCalculator.Calculate(200m,
            new List<(string, decimal)>());

        discount.Should().Be(0m);
        finalPrice.Should().Be(200m);
        code.Should().BeNull();
    }

    [Fact]
    public void PriceHistory_Create_EmptySku_FailsValidation()
    {
        var result = PriceHistory.Create(Guid.Empty, null, 100m, 90m, null, null);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }
}
