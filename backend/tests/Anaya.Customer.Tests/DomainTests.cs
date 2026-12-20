using Anaya.Customer.Domain;
using FluentAssertions;
using Xunit;

namespace Anaya.Customer.Tests;

/// <summary>
/// Domain tests for the Customer service: every factory's validation cases,
/// the Id fix (every factory assigns a non-empty Guid; two creates give
/// distinct ids — the Catalog v1 Guid.Empty outbox bug must not recur), and
/// the lifecycles (customer ACTIVE ↔ INACTIVE; loyalty account balance never
/// below zero; loyalty transactions append-only — the entity has no mutating
/// method, so history can only be added to; tier thresholds and the
/// numeric(3,2) multiplier bound; one default address per customer is a
/// handler rule, the entity only toggles the flag). No database needed.
/// </summary>
public sealed class DomainTests
{
    // ------------------------------------------------------------------
    // Id fix: every factory assigns a non-empty Guid, distinct per create.
    // ------------------------------------------------------------------

    [Fact]
    public void EveryFactory_AssignsNonEmptyDistinctIds()
    {
        var customer1 = Domain.Customer.Create("CUST-1", "Meera Joshi", "9876543210", null, null).Value!;
        var customer2 = Domain.Customer.Create("CUST-2", "Meera Joshi", "9876543210", null, null).Value!;
        customer1.Id.Should().NotBe(Guid.Empty);
        customer1.Id.Should().NotBe(customer2.Id);

        var account1 = LoyaltyAccount.Create(customer1.Id).Value!;
        var account2 = LoyaltyAccount.Create(customer1.Id).Value!;
        account1.Id.Should().NotBe(Guid.Empty);
        account1.Id.Should().NotBe(account2.Id);

        var txn1 = LoyaltyTransaction.Create(account1.Id, null, 100, LoyaltyTransaction.Earn).Value!;
        var txn2 = LoyaltyTransaction.Create(account1.Id, null, 100, LoyaltyTransaction.Earn).Value!;
        txn1.Id.Should().NotBe(Guid.Empty);
        txn1.Id.Should().NotBe(txn2.Id);

        var tier1 = LoyaltyTier.Create("SILVER", 100, 1.0m).Value!;
        var tier2 = LoyaltyTier.Create("SILVER", 100, 1.0m).Value!;
        tier1.Id.Should().NotBe(Guid.Empty);
        tier1.Id.Should().NotBe(tier2.Id);

        var address1 = CustomerAddress.Create(customer1.Id, CustomerAddress.Home, "{}", true).Value!;
        var address2 = CustomerAddress.Create(customer1.Id, CustomerAddress.Home, "{}", true).Value!;
        address1.Id.Should().NotBe(Guid.Empty);
        address1.Id.Should().NotBe(address2.Id);
    }

    // ------------------------------------------------------------------
    // Customer.
    // ------------------------------------------------------------------

    [Fact]
    public void Customer_Create_Valid_StartsActive_TrimsFields_DefaultsIdentityKeyToPhone()
    {
        var customer = Domain.Customer.Create("  CUST-1  ", "  Meera Joshi  ", "  9876543210  ",
            "  meera@example.com  ", null).Value!;

        customer.Status.Should().Be(Domain.Customer.Active);
        customer.Code.Should().Be("CUST-1");
        customer.FullName.Should().Be("Meera Joshi");
        customer.Phone.Should().Be("9876543210");
        customer.Email.Should().Be("meera@example.com");
        customer.IdentityKeyType.Should().Be(Domain.Customer.IdentityKeyPhone);
    }

    [Fact]
    public void Customer_Create_NonPhoneIdentityKey_Rejected_D3Frozen()
    {
        // D-3 frozen by Babi 2026-12-20: phone-first, no other key.
        Domain.Customer.Create("CUST-1", "Meera Joshi", "9876543210", null, "EMAIL")
            .IsFailure.Should().BeTrue();
        Domain.Customer.Create("CUST-1", "Meera Joshi", null, null, null)
            .IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Customer_Create_EmptyCode_Fails()
    {
        Domain.Customer.Create("", "Meera Joshi", "9876543210", null, null).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Customer_Create_EmptyFullName_Fails()
    {
        Domain.Customer.Create("CUST-1", "", "9876543210", null, null).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Customer_Create_BlankPhone_WhenGiven_Fails()
    {
        Domain.Customer.Create("CUST-1", "Meera Joshi", "   ", null, null).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Customer_Create_BlankEmail_WhenGiven_Fails()
    {
        Domain.Customer.Create("CUST-1", "Meera Joshi", "9876543210", "   ", null).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Customer_Update_Valid_ReplacesFields()
    {
        var customer = Domain.Customer.Create("CUST-1", "Meera Joshi", "9876543210", null, null).Value!;

        var updated = customer.Update("Meera J", "9999999999", "meera@example.com", null);

        updated.IsSuccess.Should().BeTrue();
        customer.FullName.Should().Be("Meera J");
        customer.Phone.Should().Be("9999999999");
        customer.Email.Should().Be("meera@example.com");
        customer.IdentityKeyType.Should().Be(Domain.Customer.IdentityKeyPhone);
        customer.Code.Should().Be("CUST-1");
    }

    [Fact]
    public void Customer_Update_EmptyFullName_Fails_AndLeavesFieldsUnchanged()
    {
        var customer = Domain.Customer.Create("CUST-1", "Meera Joshi", "9876543210", null, null).Value!;

        customer.Update("", "9999999999", null, null).IsFailure.Should().BeTrue();

        customer.FullName.Should().Be("Meera Joshi");
        customer.Phone.Should().Be("9876543210");
    }

    [Fact]
    public void Customer_Deactivate_FromActive_Succeeds_ThenActivate_Succeeds()
    {
        var customer = Domain.Customer.Create("CUST-1", "Meera Joshi", "9876543210", null, null).Value!;

        customer.Deactivate().IsSuccess.Should().BeTrue();
        customer.Status.Should().Be(Domain.Customer.Inactive);

        customer.Activate().IsSuccess.Should().BeTrue();
        customer.Status.Should().Be(Domain.Customer.Active);
    }

    [Fact]
    public void Customer_Deactivate_Twice_Fails()
    {
        var customer = Domain.Customer.Create("CUST-1", "Meera Joshi", "9876543210", null, null).Value!;
        customer.Deactivate();

        customer.Deactivate().IsFailure.Should().BeTrue();
        customer.Status.Should().Be(Domain.Customer.Inactive);
    }

    [Fact]
    public void Customer_Activate_WhenActive_Fails()
    {
        var customer = Domain.Customer.Create("CUST-1", "Meera Joshi", "9876543210", null, null).Value!;

        customer.Activate().IsFailure.Should().BeTrue();
        customer.Status.Should().Be(Domain.Customer.Active);
    }

    // ------------------------------------------------------------------
    // LoyaltyAccount.
    // ------------------------------------------------------------------

    [Fact]
    public void LoyaltyAccount_Create_Valid_StartsZero_NoTier()
    {
        var account = LoyaltyAccount.Create(Guid.NewGuid()).Value!;

        account.PointsBalance.Should().Be(0);
        account.Tier.Should().BeNull();
    }

    [Fact]
    public void LoyaltyAccount_Create_EmptyCustomerId_Fails()
    {
        LoyaltyAccount.Create(Guid.Empty).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void LoyaltyAccount_EarnPoints_AddsBalance()
    {
        var account = LoyaltyAccount.Create(Guid.NewGuid()).Value!;

        account.EarnPoints(100).IsSuccess.Should().BeTrue();
        account.PointsBalance.Should().Be(100);

        account.EarnPoints(50).IsSuccess.Should().BeTrue();
        account.PointsBalance.Should().Be(150);
    }

    [Fact]
    public void LoyaltyAccount_EarnPoints_ZeroOrNegative_Fails_AndLeavesBalanceUnchanged()
    {
        var account = LoyaltyAccount.Create(Guid.NewGuid()).Value!;
        account.EarnPoints(100);

        account.EarnPoints(0).IsFailure.Should().BeTrue();
        account.EarnPoints(-10).IsFailure.Should().BeTrue();
        account.PointsBalance.Should().Be(100);
    }

    [Fact]
    public void LoyaltyAccount_RedeemPoints_SubtractsBalance()
    {
        var account = LoyaltyAccount.Create(Guid.NewGuid()).Value!;
        account.EarnPoints(100);

        account.RedeemPoints(40).IsSuccess.Should().BeTrue();
        account.PointsBalance.Should().Be(60);
    }

    [Fact]
    public void LoyaltyAccount_RedeemPoints_MoreThanBalance_Fails_AndLeavesBalanceUnchanged()
    {
        var account = LoyaltyAccount.Create(Guid.NewGuid()).Value!;
        account.EarnPoints(100);

        account.RedeemPoints(101).IsFailure.Should().BeTrue();
        account.PointsBalance.Should().Be(100);
    }

    [Fact]
    public void LoyaltyAccount_RedeemPoints_ZeroOrNegative_Fails()
    {
        var account = LoyaltyAccount.Create(Guid.NewGuid()).Value!;
        account.EarnPoints(100);

        account.RedeemPoints(0).IsFailure.Should().BeTrue();
        account.RedeemPoints(-10).IsFailure.Should().BeTrue();
        account.PointsBalance.Should().Be(100);
    }

    [Fact]
    public void LoyaltyAccount_AdjustPoints_SignedDelta_Applies()
    {
        var account = LoyaltyAccount.Create(Guid.NewGuid()).Value!;
        account.EarnPoints(100);

        account.AdjustPoints(25).IsSuccess.Should().BeTrue();
        account.PointsBalance.Should().Be(125);

        account.AdjustPoints(-50).IsSuccess.Should().BeTrue();
        account.PointsBalance.Should().Be(75);
    }

    [Fact]
    public void LoyaltyAccount_AdjustPoints_Zero_Fails()
    {
        var account = LoyaltyAccount.Create(Guid.NewGuid()).Value!;
        account.EarnPoints(100);

        account.AdjustPoints(0).IsFailure.Should().BeTrue();
        account.PointsBalance.Should().Be(100);
    }

    [Fact]
    public void LoyaltyAccount_AdjustPoints_BelowZero_Fails_AndLeavesBalanceUnchanged()
    {
        var account = LoyaltyAccount.Create(Guid.NewGuid()).Value!;
        account.EarnPoints(100);

        account.AdjustPoints(-101).IsFailure.Should().BeTrue();
        account.PointsBalance.Should().Be(100);
    }

    [Fact]
    public void LoyaltyAccount_SetTier_Trims_AndBlankClears()
    {
        var account = LoyaltyAccount.Create(Guid.NewGuid()).Value!;

        account.SetTier("  SILVER  ").IsSuccess.Should().BeTrue();
        account.Tier.Should().Be("SILVER");

        account.SetTier("   ").IsSuccess.Should().BeTrue();
        account.Tier.Should().BeNull();

        account.SetTier(null).IsSuccess.Should().BeTrue();
        account.Tier.Should().BeNull();
    }

    // ------------------------------------------------------------------
    // LoyaltyTransaction (append-only: no mutating method exists).
    // ------------------------------------------------------------------

    [Fact]
    public void LoyaltyTransaction_Create_Earn_Valid_PositiveDelta()
    {
        var txn = LoyaltyTransaction.Create(Guid.NewGuid(), Guid.NewGuid(), 100,
            LoyaltyTransaction.Earn).Value!;

        txn.PointsDelta.Should().Be(100);
        txn.TxnType.Should().Be(LoyaltyTransaction.Earn);
    }

    [Fact]
    public void LoyaltyTransaction_Create_Redeem_Valid_NegativeDelta()
    {
        var txn = LoyaltyTransaction.Create(Guid.NewGuid(), null, -40,
            LoyaltyTransaction.Redeem).Value!;

        txn.PointsDelta.Should().Be(-40);
        txn.TxnType.Should().Be(LoyaltyTransaction.Redeem);
        txn.SaleId.Should().BeNull();
    }

    [Fact]
    public void LoyaltyTransaction_Create_Adjust_Valid_EitherSign()
    {
        var positive = LoyaltyTransaction.Create(Guid.NewGuid(), null, 25,
            LoyaltyTransaction.Adjust).Value!;
        positive.PointsDelta.Should().Be(25);

        var negative = LoyaltyTransaction.Create(Guid.NewGuid(), null, -25,
            LoyaltyTransaction.Adjust).Value!;
        negative.PointsDelta.Should().Be(-25);
    }

    [Fact]
    public void LoyaltyTransaction_Create_EmptyAccountId_Fails()
    {
        LoyaltyTransaction.Create(Guid.Empty, null, 100, LoyaltyTransaction.Earn)
            .IsFailure.Should().BeTrue();
    }

    [Fact]
    public void LoyaltyTransaction_Create_EmptySaleId_WhenGiven_Fails()
    {
        LoyaltyTransaction.Create(Guid.NewGuid(), Guid.Empty, 100, LoyaltyTransaction.Earn)
            .IsFailure.Should().BeTrue();
    }

    [Fact]
    public void LoyaltyTransaction_Create_BadTxnType_Fails()
    {
        LoyaltyTransaction.Create(Guid.NewGuid(), null, 100, "EXPIRE")
            .IsFailure.Should().BeTrue();
    }

    [Fact]
    public void LoyaltyTransaction_Create_Earn_NonPositiveDelta_Fails()
    {
        LoyaltyTransaction.Create(Guid.NewGuid(), null, 0, LoyaltyTransaction.Earn)
            .IsFailure.Should().BeTrue();
        LoyaltyTransaction.Create(Guid.NewGuid(), null, -10, LoyaltyTransaction.Earn)
            .IsFailure.Should().BeTrue();
    }

    [Fact]
    public void LoyaltyTransaction_Create_Redeem_NonNegativeDelta_Fails()
    {
        LoyaltyTransaction.Create(Guid.NewGuid(), null, 0, LoyaltyTransaction.Redeem)
            .IsFailure.Should().BeTrue();
        LoyaltyTransaction.Create(Guid.NewGuid(), null, 10, LoyaltyTransaction.Redeem)
            .IsFailure.Should().BeTrue();
    }

    [Fact]
    public void LoyaltyTransaction_Create_Adjust_ZeroDelta_Fails()
    {
        LoyaltyTransaction.Create(Guid.NewGuid(), null, 0, LoyaltyTransaction.Adjust)
            .IsFailure.Should().BeTrue();
    }

    // ------------------------------------------------------------------
    // LoyaltyTier.
    // ------------------------------------------------------------------

    [Fact]
    public void LoyaltyTier_Create_Valid_TrimsName()
    {
        var tier = LoyaltyTier.Create("  SILVER  ", 100, 1.5m).Value!;

        tier.Name.Should().Be("SILVER");
        tier.MinPoints.Should().Be(100);
        tier.Multiplier.Should().Be(1.5m);
    }

    [Fact]
    public void LoyaltyTier_Create_MultiplierAtBounds_Valid()
    {
        LoyaltyTier.Create("TINY", 0, 0.01m).IsSuccess.Should().BeTrue();
        LoyaltyTier.Create("MAX", 0, 9.99m).IsSuccess.Should().BeTrue();
    }

    [Fact]
    public void LoyaltyTier_Create_EmptyName_Fails()
    {
        LoyaltyTier.Create("", 100, 1.0m).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void LoyaltyTier_Create_NegativeMinPoints_Fails()
    {
        LoyaltyTier.Create("SILVER", -1, 1.0m).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void LoyaltyTier_Create_MultiplierOutOfRange_Fails()
    {
        LoyaltyTier.Create("SILVER", 100, 0m).IsFailure.Should().BeTrue();
        LoyaltyTier.Create("SILVER", 100, 10m).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void LoyaltyTier_Update_Valid_ReplacesFields()
    {
        var tier = LoyaltyTier.Create("SILVER", 100, 1.0m).Value!;

        tier.Update("GOLD", 500, 2.0m).IsSuccess.Should().BeTrue();
        tier.Name.Should().Be("GOLD");
        tier.MinPoints.Should().Be(500);
        tier.Multiplier.Should().Be(2.0m);
    }

    [Fact]
    public void LoyaltyTier_Update_Invalid_Fails_AndLeavesFieldsUnchanged()
    {
        var tier = LoyaltyTier.Create("SILVER", 100, 1.0m).Value!;

        tier.Update("", 500, 2.0m).IsFailure.Should().BeTrue();
        tier.Update("GOLD", -1, 2.0m).IsFailure.Should().BeTrue();
        tier.Update("GOLD", 500, 0m).IsFailure.Should().BeTrue();

        tier.Name.Should().Be("SILVER");
        tier.MinPoints.Should().Be(100);
        tier.Multiplier.Should().Be(1.0m);
    }

    // ------------------------------------------------------------------
    // CustomerAddress.
    // ------------------------------------------------------------------

    [Fact]
    public void CustomerAddress_Create_Valid_TrimsAddress()
    {
        var address = CustomerAddress.Create(Guid.NewGuid(), CustomerAddress.Home,
            "  {\"city\":\"Mumbai\"}  ", true).Value!;

        address.AddressType.Should().Be(CustomerAddress.Home);
        address.Address.Should().Be("{\"city\":\"Mumbai\"}");
        address.IsDefault.Should().BeTrue();
    }

    [Fact]
    public void CustomerAddress_Create_EmptyCustomerId_Fails()
    {
        CustomerAddress.Create(Guid.Empty, CustomerAddress.Home, "{}", false)
            .IsFailure.Should().BeTrue();
    }

    [Fact]
    public void CustomerAddress_Create_BadAddressType_Fails()
    {
        CustomerAddress.Create(Guid.NewGuid(), "POSTAL", "{}", false)
            .IsFailure.Should().BeTrue();
    }

    [Fact]
    public void CustomerAddress_Create_EmptyAddress_Fails()
    {
        CustomerAddress.Create(Guid.NewGuid(), CustomerAddress.Home, "   ", false)
            .IsFailure.Should().BeTrue();
    }

    [Fact]
    public void CustomerAddress_Update_Valid_ReplacesFields()
    {
        var address = CustomerAddress.Create(Guid.NewGuid(), CustomerAddress.Home,
            "{\"city\":\"Mumbai\"}", false).Value!;

        address.Update(CustomerAddress.Work, "{\"city\":\"Pune\"}", true)
            .IsSuccess.Should().BeTrue();
        address.AddressType.Should().Be(CustomerAddress.Work);
        address.Address.Should().Be("{\"city\":\"Pune\"}");
        address.IsDefault.Should().BeTrue();
    }

    [Fact]
    public void CustomerAddress_Update_Invalid_Fails_AndLeavesFieldsUnchanged()
    {
        var address = CustomerAddress.Create(Guid.NewGuid(), CustomerAddress.Home,
            "{\"city\":\"Mumbai\"}", false).Value!;

        address.Update("POSTAL", "{\"city\":\"Pune\"}", true).IsFailure.Should().BeTrue();
        address.Update(CustomerAddress.Work, "   ", true).IsFailure.Should().BeTrue();

        address.AddressType.Should().Be(CustomerAddress.Home);
        address.Address.Should().Be("{\"city\":\"Mumbai\"}");
        address.IsDefault.Should().BeFalse();
    }

    [Fact]
    public void CustomerAddress_SetDefault_TogglesFlag()
    {
        var address = CustomerAddress.Create(Guid.NewGuid(), CustomerAddress.Home,
            "{}", false).Value!;

        address.SetDefault(true).IsSuccess.Should().BeTrue();
        address.IsDefault.Should().BeTrue();

        address.SetDefault(false).IsSuccess.Should().BeTrue();
        address.IsDefault.Should().BeFalse();
    }
}
