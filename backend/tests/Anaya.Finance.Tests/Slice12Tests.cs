using Anaya.Finance.Application.Books;
using Anaya.Finance.Domain;
using FluentAssertions;
using Xunit;

namespace Anaya.Finance.Tests;

/// <summary>Slice 12 simple traditional books: posting templates balance per
/// cycle, missing tender snapshot refuses (no guessed leg), period
/// close/lock, gift-card subledger, maker-checker payment proposal with
/// minimal TDS, ageing buckets, accounting export CSV escaping.</summary>
public sealed class Slice12Tests
{
    [Fact]
    public void SaleTemplate_Balances_WithSplitTenders()
    {
        var lines = PostingTemplates.Sale(1180m, 180m, new[]
        {
            ("CASH", 500m), ("UPI", 400m), ("CREDIT", 280m),
        });
        PostingTemplates.Balances(lines).Should().BeTrue();
        lines.Should().Contain(l => l.AccountCode == TraditionalAccounts.Cash && l.Debit == 500m);
        lines.Should().Contain(l => l.AccountCode == TraditionalAccounts.UdhaarReceivable);
        lines.Should().Contain(l => l.AccountCode == TraditionalAccounts.GstOutput && l.Credit == 180m);
        lines.Should().Contain(l => l.AccountCode == TraditionalAccounts.Sales && l.Credit == 1000m);
    }

    [Fact]
    public void SaleTemplate_NoTenderSnapshot_DoesNotBalance()
    {
        var lines = PostingTemplates.Sale(1180m, 180m, Array.Empty<(string, decimal)>());
        PostingTemplates.Balances(lines).Should().BeFalse();
    }

    [Fact]
    public void SupplierInvoice_And_PaymentWithTds_Balance()
    {
        PostingTemplates.Balances(PostingTemplates.SupplierInvoice(1180m, 180m))
            .Should().BeTrue();
        var payment = PostingTemplates.SupplierPayment(1000m, 20m, "BANK");
        PostingTemplates.Balances(payment).Should().BeTrue();
        payment.Should().Contain(l => l.AccountCode == TraditionalAccounts.TdsPayable
            && l.Credit == 20m);
    }

    [Fact]
    public void Refund_Cogs_Courier_Loyalty_Balance()
    {
        PostingTemplates.Balances(PostingTemplates.Refund(590m, 90m, "CASH")).Should().BeTrue();
        PostingTemplates.Balances(PostingTemplates.Cogs(700m)).Should().BeTrue();
        PostingTemplates.Balances(PostingTemplates.CourierSettlement(1000m, 940m, 60m, 10m))
            .Should().BeTrue();
        PostingTemplates.Balances(PostingTemplates.LoyaltyLiabilityDelta(250m)).Should().BeTrue();
        PostingTemplates.Balances(PostingTemplates.LoyaltyLiabilityDelta(-250m)).Should().BeTrue();
        PostingTemplates.Balances(PostingTemplates.OpeningBalanceEntry("CASH", 5000m, 0m))
            .Should().BeTrue();
    }

    [Fact]
    public void Period_CloseLockReopen_Rules()
    {
        var period = FinancePeriod.Create("2026-12").Value!;
        period.AllowsPosting.Should().BeTrue();
        period.Lock(Guid.NewGuid()).IsFailure.Should().BeTrue(); // close first
        period.Close(Guid.NewGuid()).IsSuccess.Should().BeTrue();
        period.AllowsPosting.Should().BeFalse();
        period.Reopen().IsSuccess.Should().BeTrue();
        period.Close(Guid.NewGuid()).IsSuccess.Should().BeTrue();
        period.Lock(Guid.NewGuid()).IsSuccess.Should().BeTrue();
        period.Reopen().IsFailure.Should().BeTrue(); // locked terminal
        FinancePeriod.Create("2026-13").IsFailure.Should().BeTrue();
        FinancePeriod.PeriodOf(new DateOnly(2026, 12, 20)).Should().Be("2026-12");
    }

    [Fact]
    public void GiftCard_PartialRedeem_Exhaust_Expiry_DoubleSpendGuard()
    {
        var card = GiftCard.Issue("gc-1", 1000m, new DateOnly(2027, 12, 31), null).Value!;
        card.Code.Should().Be("GC-1");
        card.Redeem(400m, new DateOnly(2026, 12, 20)).IsSuccess.Should().BeTrue();
        card.Balance.Should().Be(600m);
        card.Redeem(700m, new DateOnly(2026, 12, 20)).IsFailure.Should().BeTrue();
        card.Redeem(600m, new DateOnly(2026, 12, 20)).IsSuccess.Should().BeTrue();
        card.Status.Should().Be(GiftCard.Exhausted);
        card.Redeem(1m, new DateOnly(2026, 12, 20)).IsFailure.Should().BeTrue();

        var expiring = GiftCard.Issue("GC-2", 100m, new DateOnly(2026, 12, 19), null).Value!;
        expiring.Redeem(10m, new DateOnly(2026, 12, 20)).IsFailure.Should().BeTrue();
        expiring.Status.Should().Be(GiftCard.Expired);
    }

    [Fact]
    public void PaymentProposal_MakerChecker_And_Tds()
    {
        var maker = Guid.NewGuid();
        var proposal = PaymentProposal.Create(Guid.NewGuid(), 1000m, 20m, "BANK", maker).Value!;
        proposal.NetAmount.Should().Be(980m);
        proposal.Decide(true, maker, null).IsFailure.Should().BeTrue(); // own proposal
        proposal.Execute(Guid.NewGuid()).IsFailure.Should().BeTrue(); // not approved
        proposal.Decide(true, Guid.NewGuid(), "ok").IsSuccess.Should().BeTrue();
        proposal.Execute(Guid.NewGuid()).IsSuccess.Should().BeTrue();
        PaymentProposal.Create(Guid.NewGuid(), 100m, 100m, "BANK", maker)
            .IsFailure.Should().BeTrue(); // TDS >= gross
    }

    [Fact]
    public void Ageing_Buckets()
    {
        var asOf = new DateOnly(2026, 12, 20);
        Ageing.Bucket(new DateOnly(2026, 12, 25), asOf).Should().Be("CURRENT");
        Ageing.Bucket(new DateOnly(2026, 12, 1), asOf).Should().Be("1-30");
        Ageing.Bucket(new DateOnly(2026, 11, 1), asOf).Should().Be("31-60");
        Ageing.Bucket(new DateOnly(2026, 10, 1), asOf).Should().Be("61-90");
        Ageing.Bucket(new DateOnly(2026, 8, 1), asOf).Should().Be("90+");
    }

    [Fact]
    public void StatementLine_MatchUnmatchIgnore()
    {
        var line = BankStatementLine.Create(null, new DateOnly(2026, 12, 20), 500m,
            "UTR1", null, "k1").Value!;
        line.Match(null, null, null).IsFailure.Should().BeTrue();
        line.Match(Guid.NewGuid(), null, "auto").IsSuccess.Should().BeTrue();
        line.Match(Guid.NewGuid(), null, null).IsFailure.Should().BeTrue();
        line.Unmatch().IsSuccess.Should().BeTrue();
        line.Ignore("bank charge").IsSuccess.Should().BeTrue();
    }

    [Fact]
    public void ExportCsv_Escapes_And_MoneyFormats()
    {
        var csv = AccountingExport.ToCsv(new[] { "a", "b" },
            new[] { new[] { "x,y", "say \"hi\"" } });
        csv.Should().Contain("\"x,y\"").And.Contain("\"say \"\"hi\"\"\"");
        AccountingExport.Money(1234.5m).Should().Be("1234.50");
    }

    [Fact]
    public void Budget_CheckMode_Validates()
    {
        var budget = Budget.Create("2026-27", "RENT", 10000m).Value!;
        budget.CheckMode.Should().Be(Budget.Warn);
        budget.SetCheckMode(Budget.Block).IsSuccess.Should().BeTrue();
        budget.SetCheckMode("STOP").IsFailure.Should().BeTrue();
    }
}
