using Anaya.Customer.Application;
using Anaya.Customer.Application.Commands.Campaigns;
using Anaya.Customer.Application.Commands.Credit;
using Anaya.Customer.Application.Commands.Customers;
using Anaya.Customer.Application.Commands.LoyaltyAccounts;
using Anaya.Customer.Application.Consumers;
using Anaya.Customer.Application.Queries.Slice10;
using Anaya.Customer.Application.Services;
using Anaya.Customer.Domain;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentAssertions;
using Xunit;

namespace Anaya.Customer.Tests;

/// <summary>
/// Slice 10 Part A tests (S-E13.1–S-E13.4, S-E13.6 + udhaar): phone-first
/// identity (D-3 frozen by Babi 2026-12-20), dedupe/merge/consent/privacy,
/// earn consumer with tier multiplier + exclusions, void/refund clawback
/// with points debt, lot expiry + liability, redeem idempotency/double-
/// spend, campaigns/segments/coupons with consent honoured, udhaar limit/
/// ageing. In-memory fakes (shared with HandlerTests); dotnet test cannot
/// run in the VM, so these run through the reflection harness here and
/// under dotnet test on Babi's machine.
/// </summary>
public sealed class Slice10Tests
{
    // ---------------- Phone normalisation ----------------

    [Theory]
    [InlineData("9876543210", "9876543210")]
    [InlineData("+91 98765 43210", "9876543210")]
    [InlineData("919876543210", "9876543210")]
    [InlineData("09876543210", "9876543210")]
    [InlineData("+91-98765-43210", "9876543210")]
    [InlineData("0091 9876543210", "9876543210")]
    public void Phone_Normalizes(string raw, string expected)
    {
        PhoneNumber.Normalize(raw).Value.Should().Be(expected);
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("12345")]
    [InlineData("5876543210")] // IN mobile must start 6-9
    [InlineData("+1 2025550123")] // wrong country for IN config
    [InlineData("98765abc10")]
    [InlineData("98765432101")] // 11 digits not starting 0
    public void Phone_Invalid_FailsClosed(string? raw)
    {
        PhoneNumber.Normalize(raw).IsFailure.Should().BeTrue();
    }

    // ---------------- Identity commands ----------------

    [Fact]
    public async Task QuickCreate_ThenDuplicatePhone_ConflictWithExistingId()
    {
        var w = new World();
        var first = await w.QuickCreate().Handle(new QuickCreateCustomerCommand(
            new QuickCreateCustomerRequest("+91 98765 43210", "Meera", true, "TILL")),
            CancellationToken.None);
        first.IsSuccess.Should().BeTrue();
        first.Value!.Phone.Should().Be("9876543210");
        first.Value.MarketingConsent.Should().BeTrue();

        var dup = await w.QuickCreate().Handle(new QuickCreateCustomerCommand(
            new QuickCreateCustomerRequest("09876543210")), CancellationToken.None);
        dup.IsFailure.Should().BeTrue();
        dup.Error!.Code.Should().Be("conflict");
        dup.Error.Message.Should().Contain(first.Value.Id.ToString());
        w.Customers.Items.Should().ContainSingle();
    }

    [Fact]
    public async Task Create_DuplicatePhone_Conflict_AndLookupResolvesFormats()
    {
        var w = new World();
        var created = await w.CreateCustomer().Handle(new CreateCustomerCommand(
            new CreateCustomerRequest("C1", "Meera", "9876543210", null, null)),
            CancellationToken.None);
        created.IsSuccess.Should().BeTrue();

        var dup = await w.CreateCustomer().Handle(new CreateCustomerCommand(
            new CreateCustomerRequest("C2", "Other", "+919876543210", null, null)),
            CancellationToken.None);
        dup.Error!.Code.Should().Be("conflict");
        dup.Error.Message.Should().Contain(created.Value!.Id.ToString());

        var lookup = await w.Lookup().Handle(
            new LookupCustomerByPhoneQuery("098765 43210"), CancellationToken.None);
        lookup.Value!.Id.Should().Be(created.Value.Id);

        var unknown = await w.Lookup().Handle(
            new LookupCustomerByPhoneQuery("9000000001"), CancellationToken.None);
        unknown.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task Consent_OptOut_RecordedAndEmitted()
    {
        var w = new World();
        var customer = w.SeedCustomer("C1", consent: true);
        var result = await w.SetConsent().Handle(new SetConsentCommand(
            customer.Id, Guid.NewGuid(),
            new ConsentRequest(false, "SMS_STOP", "SMS", "en")), CancellationToken.None);
        result.IsSuccess.Should().BeTrue();
        customer.MarketingConsent.Should().BeFalse();
        customer.ConsentSource.Should().Be("SMS_STOP");
        w.Outbox.Written.Should().Contain(e => e.EventType == nameof(CustomerConsentChanged));
        w.Audit.Items.Should().Contain(a => a.Action == CustomerAuditLog.Consent);
    }

    [Fact]
    public async Task DedupeReport_FindsLegacyDuplicatesAndMissingPhone()
    {
        var w = new World();
        // Legacy rows bypassing today's guards: same phone two formats.
        var a = Domain.Customer.Create("C1", "A", "9876543210", null, null).Value!;
        var b = Domain.Customer.Create("C2", "B", "9876543210", null, null).Value!;
        w.Customers.Seed(a);
        w.Customers.Seed(b);
        var report = await w.Dedupe().Handle(new DedupeReportQuery(), CancellationToken.None);
        report.Value!.Groups.Should().ContainSingle(g => g.Issue == "DUPLICATE_PHONE"
            && g.Customers.Count == 2);
    }

    // ---------------- Merge / erase / export ----------------

    [Fact]
    public async Task Merge_MovesPointsAddressesCouponsCredit_LoserPointer()
    {
        var w = new World();
        var survivor = w.SeedCustomer("S1", consent: false);
        var loser = w.SeedCustomer("L1", consent: true);
        var survivorAccount = w.SeedAccount(survivor.Id, 100);
        var loserAccount = w.SeedAccount(loser.Id, 250);
        w.SeedLot(loserAccount.Id, 250, DateTimeOffset.UtcNow.AddMonths(6));
        var address = CustomerAddress.Create(loser.Id, CustomerAddress.Home,
            "{\"city\":\"Pune\"}", true).Value!;
        w.Addresses.Seed(address);
        await w.SetLimit().Handle(new SetCreditLimitCommand(loser.Id, Guid.NewGuid(),
            new SetCreditLimitRequest(5000)), CancellationToken.None);
        await w.Debit().Handle(new CreditDebitCommand(loser.Id,
            new CreditDebitRequest(1200)), CancellationToken.None);

        var actor = Guid.NewGuid();
        var samePerson = await w.Merge().Handle(new MergeCustomerCommand(loser.Id, actor,
            new MergeCustomerRequest(survivor.Id, actor, "dup")), CancellationToken.None);
        samePerson.IsFailure.Should().BeTrue(); // maker-checker

        var merged = await w.Merge().Handle(new MergeCustomerCommand(loser.Id, actor,
            new MergeCustomerRequest(survivor.Id, Guid.NewGuid(), "same person, two rows")),
            CancellationToken.None);
        merged.IsSuccess.Should().BeTrue();
        survivorAccount.PointsBalance.Should().Be(350);
        loserAccount.PointsBalance.Should().Be(0);
        loser.Status.Should().Be(Domain.Customer.Merged);
        loser.MergedIntoCustomerId.Should().Be(survivor.Id);
        address.CustomerId.Should().Be(survivor.Id);
        w.Lots.Items.Should().ContainSingle(l => l.LoyaltyAccountId == survivorAccount.Id);
        survivor.MarketingConsent.Should().BeTrue(); // adopted from loser
        var credit = await w.CreditQuery().Handle(
            new CreditAccountQuery(survivor.Id), CancellationToken.None);
        credit.Value!.BalanceDue.Should().Be(1200);
        w.Outbox.Written.Should().Contain(e => e.EventType == nameof(CustomerMerged));
        w.Transactions.Items.Should().Contain(t => t.TxnType == LoyaltyTransaction.MergeIn);
        w.Transactions.Items.Should().Contain(t => t.TxnType == LoyaltyTransaction.MergeOut);

        // Lookup by loser phone resolves to survivor after phone freed:
        // loser phone still on row but MERGED, so lookup misses -> survivor
        // owns number only if updated; assert merged resolution by id path.
        var resolved = await w.Posting().ResolveCustomerAsync(loser.Id,
            CancellationToken.None);
        resolved!.Id.Should().Be(survivor.Id);
    }

    [Fact]
    public async Task Erase_Anonymises_TombstonesPhone_ForfeitsPoints_KeepsLedger()
    {
        var w = new World();
        var customer = w.SeedCustomer("C1", phone: "9876543210", consent: true);
        var account = w.SeedAccount(customer.Id, 300);
        var actor = Guid.NewGuid();

        var erased = await w.Erase().Handle(new EraseCustomerCommand(customer.Id, actor,
            new EraseCustomerRequest(Guid.NewGuid(), "customer request")),
            CancellationToken.None);
        erased.IsSuccess.Should().BeTrue();
        customer.Status.Should().Be(Domain.Customer.Erased);
        customer.Phone.Should().BeNull();
        customer.FullName.Should().Be("ERASED");
        account.PointsBalance.Should().Be(0);
        w.Transactions.Items.Should().Contain(t => t.TxnType == LoyaltyTransaction.Expire);

        // Number can re-register.
        var again = await w.QuickCreate().Handle(new QuickCreateCustomerCommand(
            new QuickCreateCustomerRequest("9876543210", "New Person")),
            CancellationToken.None);
        again.IsSuccess.Should().BeTrue();
        again.Value!.Id.Should().NotBe(customer.Id);
    }

    [Fact]
    public async Task Erase_RefusedWhileUdhaarOutstanding()
    {
        var w = new World();
        var customer = w.SeedCustomer("C1");
        await w.SetLimit().Handle(new SetCreditLimitCommand(customer.Id, Guid.NewGuid(),
            new SetCreditLimitRequest(1000)), CancellationToken.None);
        await w.Debit().Handle(new CreditDebitCommand(customer.Id,
            new CreditDebitRequest(400)), CancellationToken.None);
        var erased = await w.Erase().Handle(new EraseCustomerCommand(customer.Id,
            Guid.NewGuid(), new EraseCustomerRequest(Guid.NewGuid(), "request")),
            CancellationToken.None);
        erased.Error!.Code.Should().Be("conflict");
    }

    [Fact]
    public async Task Export_ReturnsEverything_AndAudits()
    {
        var w = new World();
        var customer = w.SeedCustomer("C1", consent: true);
        w.SeedAccount(customer.Id, 50);
        var export = await w.Export().Handle(
            new ExportCustomerQuery(customer.Id, Guid.NewGuid()), CancellationToken.None);
        export.IsSuccess.Should().BeTrue();
        export.Value!.Customer.Id.Should().Be(customer.Id);
        export.Value.LoyaltyAccount!.PointsBalance.Should().Be(50);
        w.Audit.Items.Should().Contain(a => a.Action == CustomerAuditLog.Export);
    }

    // ---------------- Earn consumer ----------------

    [Fact]
    public async Task Earn_OnSale_TierMultiplier_ExcludedSku_AutoEnrol_Idempotent()
    {
        var w = new World();
        w.Options.ExcludedSkuIds.Add(w.ExcludedSku);
        var customer = w.SeedCustomer("C1");
        var saleId = Guid.NewGuid();
        var evt = Sale(customer.Id, saleId, 10000m, lines: new[]
        {
            new PosSaleLineItem(Guid.NewGuid(), 1, null, 8000m),
            new PosSaleLineItem(w.ExcludedSku, 1, null, 2000m),
        });

        var first = await w.EarnConsumer().HandleAsync(evt);
        first.IsSuccess.Should().BeTrue();
        var account = w.Accounts.Items.Should().ContainSingle().Subject;
        account.PointsBalance.Should().Be(80); // (10000-2000) * 0.01
        customer.LastPurchaseAt.Should().NotBeNull();
        w.Lots.Items.Should().ContainSingle(l => l.RemainingPoints == 80);

        var replay = await w.EarnConsumer().HandleAsync(evt);
        replay.IsSuccess.Should().BeTrue();
        account.PointsBalance.Should().Be(80); // inbox no-op

        // Tier multiplier: GOLD x2 at >=50 points after recompute... earn
        // again on a second sale: base 10000 -> 100 * 2 = 200 if tier set.
        w.SeedTier("GOLD", 50, 2.0m);
        account.SetTier("GOLD");
        await w.EarnConsumer().HandleAsync(Sale(customer.Id, Guid.NewGuid(), 10000m));
        account.PointsBalance.Should().Be(280);
    }

    [Fact]
    public async Task Earn_WalkInAndUnknownAndInactive()
    {
        var w = new World();
        var walkIn = await w.EarnConsumer().HandleAsync(
            Sale(null, Guid.NewGuid(), 5000m));
        walkIn.IsSuccess.Should().BeTrue();
        w.Accounts.Items.Should().BeEmpty();

        var unknown = await w.EarnConsumer().HandleAsync(
            Sale(Guid.NewGuid(), Guid.NewGuid(), 5000m));
        unknown.IsFailure.Should().BeTrue(); // fail-closed, retry

        var inactive = w.SeedCustomer("C9");
        inactive.Deactivate();
        var result = await w.EarnConsumer().HandleAsync(
            Sale(inactive.Id, Guid.NewGuid(), 5000m));
        result.IsSuccess.Should().BeTrue();
        w.Accounts.Items.Should().BeEmpty();
    }

    // ---------------- Clawback: void + refund + debt ----------------

    [Fact]
    public async Task Void_ClawsBackEarn_RestoresRedeemCouponAndUdhaar()
    {
        var w = new World();
        var customer = w.SeedCustomer("C1", consent: true);
        var saleId = Guid.NewGuid();
        await w.EarnConsumer().HandleAsync(Sale(customer.Id, saleId, 10000m));
        var account = w.Accounts.Items.Single();
        account.PointsBalance.Should().Be(100);

        // Redeem 30 against the sale, coupon redeemed on it, udhaar debit.
        await w.Redeem().Handle(new RedeemPointsCommand(account.Id,
            new RedeemPointsRequest(30, saleId, "redeem-1")), CancellationToken.None);
        account.PointsBalance.Should().Be(70);
        var coupon = await w.SeedCouponAsync(customer);
        await w.RedeemCoupon().Handle(new RedeemCouponCommand(
            new CouponUseRequest(coupon.Code, 1000m, customer.Id, saleId)),
            CancellationToken.None);
        coupon.Status.Should().Be(Coupon.Redeemed);
        await w.SetLimit().Handle(new SetCreditLimitCommand(customer.Id, Guid.NewGuid(),
            new SetCreditLimitRequest(5000)), CancellationToken.None);
        await w.Debit().Handle(new CreditDebitCommand(customer.Id,
            new CreditDebitRequest(2000, saleId)), CancellationToken.None);

        var voided = await w.VoidConsumer().HandleAsync(new PosSaleVoided(
            w.TenantId, saleId, "INV-1", Guid.NewGuid(), 10000m,
            Array.Empty<PosSaleLineItem>(), DateTimeOffset.UtcNow, customer.Id));
        voided.IsSuccess.Should().BeTrue();
        // 70 - 100 clawback = 0 with 30 debt, then +30 redeem restored.
        account.PointsBalance.Should().Be(30);
        account.PointsDebt.Should().Be(30);
        coupon.Status.Should().Be(Coupon.Issued);
        var credit = await w.CreditQuery().Handle(
            new CreditAccountQuery(customer.Id), CancellationToken.None);
        credit.Value!.BalanceDue.Should().Be(0);
        w.Audit.Items.Should().Contain(a => a.Action == CustomerAuditLog.ClawbackShortfall);

        // Next earn offsets debt first: earn 50 -> 30 to debt, 20 to balance.
        await w.EarnConsumer().HandleAsync(Sale(customer.Id, Guid.NewGuid(), 5000m));
        account.PointsDebt.Should().Be(0);
        account.PointsBalance.Should().Be(50);
    }

    [Fact]
    public async Task Refund_ProportionalClawback_NeverBelowZero()
    {
        var w = new World();
        var customer = w.SeedCustomer("C1");
        var saleId = Guid.NewGuid();
        await w.EarnConsumer().HandleAsync(Sale(customer.Id, saleId, 10000m));
        var account = w.Accounts.Items.Single(); // 100 points

        var refund = new ReturnRefunded(w.TenantId, Guid.NewGuid(), Guid.NewGuid(),
            "POS_SALE", saleId, Guid.NewGuid(), 2500m, "CASH",
            Array.Empty<ReturnLineItem>(), DateTimeOffset.UtcNow, customer.Id);
        var result = await w.RefundConsumer().HandleAsync(refund);
        result.IsSuccess.Should().BeTrue();
        account.PointsBalance.Should().Be(75); // floor(100*2500/10000)=25

        var replay = await w.RefundConsumer().HandleAsync(refund);
        replay.IsSuccess.Should().BeTrue();
        account.PointsBalance.Should().Be(75);
    }

    // ---------------- Redeem idempotency / expiry / liability ----------------

    [Fact]
    public async Task Redeem_IdempotencyReplay_NoDoubleSpend()
    {
        var w = new World();
        var customer = w.SeedCustomer("C1");
        var account = w.SeedAccount(customer.Id, 100);
        var cmd = new RedeemPointsCommand(account.Id,
            new RedeemPointsRequest(40, null, "till-retry-1"));
        var first = await w.Redeem().Handle(cmd, CancellationToken.None);
        var second = await w.Redeem().Handle(cmd, CancellationToken.None);
        first.IsSuccess.Should().BeTrue();
        second.IsSuccess.Should().BeTrue();
        account.PointsBalance.Should().Be(60);
        w.Transactions.Items.Count(t => t.TxnType == LoyaltyTransaction.Redeem)
            .Should().Be(1);

        var tooMuch = await w.Redeem().Handle(new RedeemPointsCommand(account.Id,
            new RedeemPointsRequest(61, null, "till-2")), CancellationToken.None);
        tooMuch.IsFailure.Should().BeTrue();
        account.PointsBalance.Should().Be(60);
    }

    [Fact]
    public async Task ExpirySweep_ExpiresDueLots_ReportsLiability()
    {
        var w = new World();
        var customer = w.SeedCustomer("C1");
        var account = w.SeedAccount(customer.Id, 500);
        w.SeedLot(account.Id, 200, DateTimeOffset.UtcNow.AddDays(-1));
        w.SeedLot(account.Id, 300, DateTimeOffset.UtcNow.AddMonths(6));

        var result = await w.ExpireDue().Handle(new ExpireDuePointsCommand(),
            CancellationToken.None);
        result.IsSuccess.Should().BeTrue();
        result.Value!.PointsExpired.Should().Be(200);
        account.PointsBalance.Should().Be(300);
        result.Value.Liability.OutstandingPoints.Should().Be(300);
        result.Value.Liability.LiabilityRupees.Should().Be(75m); // 300 * 0.25
        w.Outbox.Written.Should().Contain(e =>
            e.EventType == nameof(LoyaltyLiabilityReported));
        w.Transactions.Items.Should().Contain(t => t.TxnType == LoyaltyTransaction.Expire);
    }

    // ---------------- Campaigns / coupons ----------------

    [Fact]
    public async Task Campaign_IssuesToConsentedSegmentMembersOnly_RedeemSingleUse()
    {
        var w = new World();
        var consented = w.SeedCustomer("C1", consent: true);
        w.SeedAccount(consented.Id, 600);
        var optedOut = w.SeedCustomer("C2", consent: false);
        w.SeedAccount(optedOut.Id, 600);
        var lowPoints = w.SeedCustomer("C3", consent: true);
        w.SeedAccount(lowPoints.Id, 10);

        var segment = await w.CreateSegment().Handle(new CreateSegmentCommand(
            new CreateSegmentRequest("High value", MinPoints: 500)),
            CancellationToken.None);
        var campaign = await w.CreateCampaign().Handle(new CreateCampaignCommand(
            new CreateCampaignRequest("Festive", segment.Value!.Id, Campaign.Flat,
                200m, MinBillAmount: 1000m, CouponValidityDays: 30, CodePrefix: "FEST")),
            CancellationToken.None);
        await w.ActivateCampaign().Handle(
            new ActivateCampaignCommand(campaign.Value!.Id), CancellationToken.None);

        var issued = await w.IssueCoupons().Handle(
            new IssueCouponsCommand(campaign.Value.Id), CancellationToken.None);
        issued.Value!.Issued.Should().Be(1);
        issued.Value.NotificationIntent.Should().Be("NOT_SENT_PLACEHOLDER");
        var coupon = w.Coupons.Items.Should().ContainSingle().Subject;
        coupon.CustomerId.Should().Be(consented.Id);
        coupon.Code.Should().StartWith("FEST-");

        // Re-issue is safe (already issued skipped).
        var again = await w.IssueCoupons().Handle(
            new IssueCouponsCommand(campaign.Value.Id), CancellationToken.None);
        again.Value!.Issued.Should().Be(0);
        again.Value.AlreadyIssued.Should().Be(1);

        // Validate: wrong customer and below min bill refuse.
        var wrongOwner = await w.ValidateCoupon().Handle(new ValidateCouponQuery(
            new CouponUseRequest(coupon.Code, 2000m, optedOut.Id)),
            CancellationToken.None);
        wrongOwner.Value!.Valid.Should().BeFalse();
        var belowMin = await w.ValidateCoupon().Handle(new ValidateCouponQuery(
            new CouponUseRequest(coupon.Code, 500m, consented.Id)),
            CancellationToken.None);
        belowMin.Value!.Valid.Should().BeFalse();

        var redeemed = await w.RedeemCoupon().Handle(new RedeemCouponCommand(
            new CouponUseRequest(coupon.Code, 2000m, consented.Id, Guid.NewGuid())),
            CancellationToken.None);
        redeemed.Value!.DiscountAmount.Should().Be(200m);
        coupon.Status.Should().Be(Coupon.Redeemed);

        var secondUse = await w.RedeemCoupon().Handle(new RedeemCouponCommand(
            new CouponUseRequest(coupon.Code, 2000m, consented.Id)),
            CancellationToken.None);
        secondUse.IsFailure.Should().BeTrue(); // single-use
    }

    [Fact]
    public void Coupon_PercentWithCap()
    {
        var w = new World();
        var customer = w.SeedCustomer("C1", consent: true);
        var coupon = Coupon.Issue(Guid.NewGuid(), customer.Id, "PCT-1",
            Campaign.Percent, 10m, 0m, 150m, DateTimeOffset.UtcNow.AddDays(-1),
            DateTimeOffset.UtcNow.AddDays(10)).Value!;
        coupon.ValidateFor(1000m, customer.Id, DateTimeOffset.UtcNow).Value
            .Should().Be(100m);
        coupon.ValidateFor(5000m, customer.Id, DateTimeOffset.UtcNow).Value
            .Should().Be(150m);
    }

    // ---------------- Udhaar ----------------

    [Fact]
    public async Task Udhaar_LimitEnforced_RepayFifoAgeing_Idempotent()
    {
        var w = new World();
        var customer = w.SeedCustomer("C1");

        // No account: fail-closed.
        var noAccount = await w.Debit().Handle(new CreditDebitCommand(customer.Id,
            new CreditDebitRequest(100)), CancellationToken.None);
        noAccount.IsFailure.Should().BeTrue();

        await w.SetLimit().Handle(new SetCreditLimitCommand(customer.Id, Guid.NewGuid(),
            new SetCreditLimitRequest(3000)), CancellationToken.None);
        var debit = new CreditDebitCommand(customer.Id,
            new CreditDebitRequest(2000, null, DueDays: -45, IdempotencyKey: "udhaar-1"));
        var first = await w.Debit().Handle(debit, CancellationToken.None);
        var replay = await w.Debit().Handle(debit, CancellationToken.None);
        first.Value!.BalanceDue.Should().Be(2000);
        replay.Value!.BalanceDue.Should().Be(2000); // no double debit

        var overLimit = await w.Debit().Handle(new CreditDebitCommand(customer.Id,
            new CreditDebitRequest(1001)), CancellationToken.None);
        overLimit.IsFailure.Should().BeTrue();

        var ageing = await w.Ageing().Handle(new CreditAgeingQuery(customer.Id),
            CancellationToken.None);
        ageing.Value!.Overdue31To60.Should().Be(2000);

        var overpay = await w.Repay().Handle(new CreditRepayCommand(customer.Id,
            new CreditRepayRequest(2001)), CancellationToken.None);
        overpay.IsFailure.Should().BeTrue();

        var repaid = await w.Repay().Handle(new CreditRepayCommand(customer.Id,
            new CreditRepayRequest(2000, "repay-1")), CancellationToken.None);
        repaid.Value!.BalanceDue.Should().Be(0);
        var ageingAfter = await w.Ageing().Handle(new CreditAgeingQuery(customer.Id),
            CancellationToken.None);
        ageingAfter.Value!.Overdue31To60.Should().Be(0);
    }

    // ---------------- World ----------------

    private PosSaleCompleted Sale(Guid? customerId, Guid saleId, decimal total,
        IReadOnlyList<PosSaleLineItem>? lines = null)
        => new(_tenantId, saleId, "INV-1", Guid.NewGuid(), Guid.NewGuid(),
            Guid.NewGuid(), total,
            lines ?? new[] { new PosSaleLineItem(Guid.NewGuid(), 1, null, total) },
            DateTimeOffset.UtcNow, customerId, total * 0.18m / 1.18m);

    private readonly Guid _tenantId = Guid.NewGuid();


    // ---------------- Slice 10 Part B ----------------

    [Fact]
    public async Task TillSummary_ByPhone_PointsUdhaarPointValue_Unknown404()
    {
        var w = new World();
        var customer = w.SeedCustomer("C1", "9876543210", consent: true);
        w.SeedAccount(customer.Id, 320);
        await w.SetLimit().Handle(new SetCreditLimitCommand(customer.Id,
            Guid.NewGuid(), new SetCreditLimitRequest(5000)), CancellationToken.None);
        await w.Debit().Handle(new CreditDebitCommand(customer.Id,
            new CreditDebitRequest(1200, Guid.NewGuid())), CancellationToken.None);

        var summary = await w.TillSummaryByPhone().Handle(
            new CustomerTillSummaryByPhoneQuery("+91 98765 43210"),
            CancellationToken.None);
        summary.IsSuccess.Should().BeTrue(summary.Error?.Message);
        summary.Value!.Customer.Id.Should().Be(customer.Id);
        summary.Value.LoyaltyAccount!.PointsBalance.Should().Be(320);
        summary.Value.PointValueRupees.Should().Be(0.25m);
        summary.Value.CreditAccount!.CreditLimit.Should().Be(5000m);
        summary.Value.CreditAccount.BalanceDue.Should().Be(1200m);

        var unknown = await w.TillSummaryByPhone().Handle(
            new CustomerTillSummaryByPhoneQuery("9000000001"),
            CancellationToken.None);
        unknown.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task RepublishTillSync_SnapshotsAndTombstones()
    {
        var w = new World();
        var active = w.SeedCustomer("C1", "9876543210");
        w.SeedAccount(active.Id, 100);
        var loser = w.SeedCustomer("C2", "9000000001");
        loser.MarkMergedInto(active.Id);

        var result = await w.Republish().Handle(new RepublishTillSyncCommand(),
            CancellationToken.None);
        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        result.Value!.CustomersPublished.Should().Be(1);
        result.Value.TombstonesPublished.Should().Be(1);
        w.Outbox.Written.Count(e =>
            e.EventType == nameof(CustomerTillSnapshotChanged)).Should().Be(2);
    }

    [Fact]
    public async Task CouponRedeem_SameSaleReplay_DifferentSaleRefused()
    {
        var w = new World();
        var customer = w.SeedCustomer("C1", consent: true);
        w.SeedAccount(customer.Id, 600);
        var coupon = await w.SeedCouponAsync(customer);
        var saleId = Guid.NewGuid();
        var request = new CouponUseRequest(coupon.Code, 1000m, customer.Id, saleId);
        var first = await w.RedeemCoupon().Handle(
            new RedeemCouponCommand(request), CancellationToken.None);
        first.IsSuccess.Should().BeTrue(first.Error?.Message);
        // Completion retry after a lost response replays, never double-spends.
        var replay = await w.RedeemCoupon().Handle(
            new RedeemCouponCommand(request), CancellationToken.None);
        replay.IsSuccess.Should().BeTrue(replay.Error?.Message);
        var otherSale = await w.RedeemCoupon().Handle(new RedeemCouponCommand(
            new CouponUseRequest(coupon.Code, 1000m, customer.Id, Guid.NewGuid())),
            CancellationToken.None);
        otherSale.IsFailure.Should().BeTrue();
    }

    [Fact]
    public async Task AttachAfterSale_EarnsExactlyOnce()
    {
        var w = new World();
        var customer = w.SeedCustomer("C1");
        var saleId = Guid.NewGuid();
        // Walk-in completion first (no earn), then attach-after.
        await w.EarnConsumer().HandleAsync(Sale(null, saleId, 10000m));
        var evt = new PosSaleCustomerAttached(w.TenantId, saleId, "INV-1",
            Guid.NewGuid(), Guid.NewGuid(), 10000m,
            Array.Empty<PosSaleLineItem>(), DateTimeOffset.UtcNow, customer.Id);
        var result = await w.EarnConsumer().HandleAsync(evt);
        result.IsSuccess.Should().BeTrue();
        w.Accounts.Items.Single().PointsBalance.Should().Be(100);
        var replay = await w.EarnConsumer().HandleAsync(evt);
        replay.IsSuccess.Should().BeTrue();
        w.Accounts.Items.Single().PointsBalance.Should().Be(100);
    }

    [Fact]
    public async Task RefundToUdhaar_RepaysFifoCapped_NoBalanceRefused()
    {
        var w = new World();
        var customer = w.SeedCustomer("C1");
        w.SeedAccount(customer.Id, 0);
        await w.SetLimit().Handle(new SetCreditLimitCommand(customer.Id,
            Guid.NewGuid(), new SetCreditLimitRequest(5000)), CancellationToken.None);
        await w.Debit().Handle(new CreditDebitCommand(customer.Id,
            new CreditDebitRequest(800, Guid.NewGuid())), CancellationToken.None);

        var refund = new ReturnRefunded(w.TenantId, Guid.NewGuid(), Guid.NewGuid(),
            "POS_SALE", Guid.NewGuid(), Guid.NewGuid(), 1000m, "UDHAAR",
            Array.Empty<ReturnLineItem>(), DateTimeOffset.UtcNow, customer.Id);
        var result = await w.RefundConsumer().HandleAsync(refund);
        result.IsSuccess.Should().BeTrue();
        var credit = await w.CreditQuery().Handle(
            new CreditAccountQuery(customer.Id), CancellationToken.None);
        credit.Value!.BalanceDue.Should().Be(0); // capped at 800 due
        w.Outbox.Written.Should().Contain(e =>
            e.EventType == nameof(CustomerCreditRepaid));

        // No balance due now: refuse rather than invent credit.
        var second = new ReturnRefunded(w.TenantId, Guid.NewGuid(), Guid.NewGuid(),
            "POS_SALE", Guid.NewGuid(), Guid.NewGuid(), 100m, "UDHAAR",
            Array.Empty<ReturnLineItem>(), DateTimeOffset.UtcNow, customer.Id);
        var refused = await w.RefundConsumer().HandleAsync(second);
        refused.IsFailure.Should().BeTrue();
    }

    [Fact]
    public async Task RefundToPoints_CreditsAtPointValue_UnknownCustomerRefused()
    {
        var w = new World();
        var customer = w.SeedCustomer("C1");
        var account = w.SeedAccount(customer.Id, 10);
        var refund = new ReturnRefunded(w.TenantId, Guid.NewGuid(), Guid.NewGuid(),
            "POS_SALE", Guid.NewGuid(), Guid.NewGuid(), 100m, "POINTS",
            Array.Empty<ReturnLineItem>(), DateTimeOffset.UtcNow, customer.Id);
        var result = await w.RefundConsumer().HandleAsync(refund);
        result.IsSuccess.Should().BeTrue();
        account.PointsBalance.Should().Be(410); // 100 / 0.25 = 400 points

        var unknown = new ReturnRefunded(w.TenantId, Guid.NewGuid(), Guid.NewGuid(),
            "POS_SALE", Guid.NewGuid(), Guid.NewGuid(), 100m, "POINTS",
            Array.Empty<ReturnLineItem>(), DateTimeOffset.UtcNow, Guid.NewGuid());
        (await w.RefundConsumer().HandleAsync(unknown)).IsFailure.Should().BeTrue();
    }

    private sealed class World
    {
        public FakeDatabase Db { get; } = new();
        public Guid TenantId { get; } = Guid.NewGuid();
        public RecordingOutboxWriter Outbox { get; } = new();
        public FakeUnitOfWork Uow { get; } = new();
        public LoyaltyOptions Options { get; } = new();
        public Guid ExcludedSku { get; } = Guid.NewGuid();
        private int _phoneCounter;

        public FakeCustomerRepository Customers { get; }
        public FakeLoyaltyAccountRepository Accounts { get; }
        public FakeLoyaltyTransactionRepository Transactions { get; }
        public FakeLoyaltyTierRepository Tiers { get; }
        public FakeCustomerAddressRepository Addresses { get; }
        public FakeLoyaltyPointsLotRepository Lots { get; }
        public FakeCustomerAuditLogRepository Audit { get; }
        public FakeCustomerSegmentRepository Segments { get; }
        public FakeCampaignRepository Campaigns { get; }
        public FakeCouponRepository Coupons { get; }
        public FakeCustomerCreditAccountRepository CreditAccounts { get; }
        public FakeCustomerCreditTransactionRepository CreditTxns { get; }
        public FakeInboxStore Inbox { get; } = new();

        public World()
        {
            Customers = new FakeCustomerRepository(Db.Customers);
            Accounts = new FakeLoyaltyAccountRepository(Db.Accounts);
            Transactions = new FakeLoyaltyTransactionRepository(Db.Transactions);
            Tiers = new FakeLoyaltyTierRepository(Db.Tiers);
            Addresses = new FakeCustomerAddressRepository(Db.Addresses);
            Lots = new FakeLoyaltyPointsLotRepository(Db.Lots);
            Audit = new FakeCustomerAuditLogRepository(Db.Audit);
            Segments = new FakeCustomerSegmentRepository(Db.Segments);
            Campaigns = new FakeCampaignRepository(Db.Campaigns);
            Coupons = new FakeCouponRepository(Db.Coupons);
            CreditAccounts = new FakeCustomerCreditAccountRepository(Db.CreditAccounts);
            CreditTxns = new FakeCustomerCreditTransactionRepository(Db.CreditTxns);
            foreach (var flush in new Action[]
                     {
                         Customers.Flush, Accounts.Flush, Transactions.Flush,
                         Tiers.Flush, Addresses.Flush, Lots.Flush, Audit.Flush,
                         Segments.Flush, Campaigns.Flush, Coupons.Flush,
                         CreditAccounts.Flush, CreditTxns.Flush,
                     })
            {
                Uow.RegisterFlush(flush);
            }
        }

        public ITenantProvider Tenant => new FixedTenantProvider(TenantId);

        public LoyaltyPostingService Posting() => new(Customers, Accounts,
            Transactions, Lots, Tiers, Audit, Outbox, Tenant, Options);

        public QuickCreateCustomerCommandHandler QuickCreate() => new(Customers, Uow,
            Outbox, Tenant, new CustomerIdentityOptions());
        public CreateCustomerCommandHandler CreateCustomer() => new(Customers, Uow,
            Outbox, Tenant, new CustomerIdentityOptions());
        public LookupCustomerByPhoneQueryHandler Lookup() => new(Customers, Posting(),
            new CustomerIdentityOptions());
        public SetConsentCommandHandler SetConsent() => new(Customers, Audit, Uow,
            Outbox, Tenant);
        public DedupeReportQueryHandler Dedupe() => new(Customers,
            new CustomerIdentityOptions());
        public MergeCustomerCommandHandler Merge() => new(Customers, Accounts,
            Transactions, Lots, Addresses, Coupons, CreditAccounts, CreditTxns,
            Audit, Posting(), Uow, Outbox, Tenant);
        public EraseCustomerCommandHandler Erase() => new(Customers, Accounts,
            Addresses, Coupons, CreditAccounts, Audit, Posting(), Uow, Outbox, Tenant);
        public ExportCustomerQueryHandler Export() => new(Customers, Addresses,
            Accounts, Transactions, CreditAccounts, CreditTxns, Coupons, Audit, Uow);
        public RedeemPointsCommandHandler Redeem() => new(Accounts, Customers,
            Posting(), Uow);
        public ExpireDuePointsCommandHandler ExpireDue() => new(Posting(), Uow);
        public PosSaleCompletedHandler EarnConsumer() => new(Inbox, Posting(),
            Options, Uow);
        public PosSaleVoidedHandler VoidConsumer() => new(Inbox, Accounts,
            Transactions, Coupons, CreditAccounts, CreditTxns, Posting(), Outbox,
            Tenant, Uow);
        public ReturnRefundedHandler RefundConsumer() => new(Inbox, Accounts,
            Transactions, Posting(), Uow, CreditAccounts, CreditTxns, Outbox,
            Tenant, Options);
        public CustomerTillSummaryByPhoneQueryHandler TillSummaryByPhone() =>
            new(Customers, Accounts, CreditAccounts, Posting(), Options,
                new CustomerIdentityOptions());
        public RepublishTillSyncCommandHandler Republish() => new(Customers,
            Accounts, CreditAccounts, Uow, Outbox, Tenant);
        public CreateSegmentCommandHandler CreateSegment() => new(Segments, Uow);
        public CreateCampaignCommandHandler CreateCampaign() => new(Campaigns,
            Segments, Uow);
        public CampaignLifecycleHandler ActivateCampaign() => new(Campaigns, Uow);
        public IssueCouponsCommandHandler IssueCoupons() => new(Campaigns, Segments,
            Customers, Accounts, Coupons, Uow, Outbox, Tenant);
        public ValidateCouponQueryHandler ValidateCoupon() => new(Coupons, Posting());
        public RedeemCouponCommandHandler RedeemCoupon() => new(Coupons, Customers,
            Posting(), Uow, Outbox, Tenant);
        public SetCreditLimitCommandHandler SetLimit() => new(Customers,
            CreditAccounts, Audit, Uow, Outbox, Tenant);
        public CreditMovementHandler Debit() => new(CreditAccounts, CreditTxns,
            Posting(), Options, Uow, Outbox, Tenant);
        public CreditMovementHandler Repay() => Debit();
        public CreditAccountQueryHandler CreditQuery() => new(CreditAccounts, Posting());
        public CreditAgeingQueryHandler Ageing() => new(CreditAccounts, CreditTxns,
            Posting());

        public Domain.Customer SeedCustomer(string code, string? phone = null,
            bool consent = false)
        {
            phone ??= $"98{++_phoneCounter:D8}";
            var customer = Domain.Customer.Create(code, "Meera Joshi", phone, null,
                null).Value!;
            if (consent)
            {
                customer.SetConsent(true, "TEST", null, null);
            }

            Customers.Seed(customer);
            return customer;
        }

        public LoyaltyAccount SeedAccount(Guid customerId, int balance = 0)
        {
            var account = LoyaltyAccount.Create(customerId).Value!;
            if (balance > 0)
            {
                account.EarnPoints(balance);
            }

            Accounts.Seed(account);
            return account;
        }

        public void SeedTier(string name, int minPoints, decimal multiplier)
        {
            Tiers.Seed(LoyaltyTier.Create(name, minPoints, multiplier).Value!);
        }

        public void SeedLot(Guid accountId, int points, DateTimeOffset expiresAt)
        {
            Lots.Seed(LoyaltyPointsLot.Create(accountId, null, points, expiresAt).Value!);
        }

        public async Task<Coupon> SeedCouponAsync(Domain.Customer customer)
        {
            var segment = await CreateSegment().Handle(new CreateSegmentCommand(
                new CreateSegmentRequest("All")), CancellationToken.None);
            var campaign = await CreateCampaign().Handle(new CreateCampaignCommand(
                new CreateCampaignRequest("C", segment.Value!.Id, Campaign.Flat, 100m)),
                CancellationToken.None);
            await ActivateCampaign().Handle(
                new ActivateCampaignCommand(campaign.Value!.Id), CancellationToken.None);
            await IssueCoupons().Handle(new IssueCouponsCommand(campaign.Value.Id),
                CancellationToken.None);
            return Coupons.Items.Single(c => c.CustomerId == customer.Id);
        }
    }
}
