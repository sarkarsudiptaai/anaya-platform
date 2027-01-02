using Anaya.Identity.Domain;
using FluentAssertions;
using Xunit;

namespace Anaya.Identity.Tests;

/// <summary>Owner console + invite domain rules (2027-01-02 GTM slice).
/// Pure unit tests, no database.</summary>
public sealed class OwnerConsoleDomainTests
{
    [Fact]
    public void PlatformOwner_IsNotInTenantCatalog()
    {
        // Cataloguing it would hand it to every tenant OWNER.
        PermissionCatalog.All.Should().NotContain(PermissionCatalog.PlatformOwner);
        PermissionCatalog.OwnerPermissions.Should().NotContain(PermissionCatalog.PlatformOwner);
    }

    [Fact]
    public void Tenant_SetPlan_ValidatesBillingStatus()
    {
        var tenant = Tenant.Create("SHOP1", "Shop One", null).Value!;
        tenant.PlanCode.Should().Be("TRIAL");
        tenant.SetPlan("starter", null, "past_due").IsSuccess.Should().BeTrue();
        tenant.PlanCode.Should().Be("STARTER");
        tenant.BillingStatus.Should().Be(Tenant.BillingPastDue);
        tenant.SetPlan("STARTER", null, "WHATEVER").IsFailure.Should().BeTrue();
    }

    [Fact]
    public void BillingInvoice_Lifecycle_IssueMarkPaidVoidRules()
    {
        var invoice = TenantBillingInvoice.Create(Guid.NewGuid(), "INV-1", "STARTER",
            new DateOnly(2027, 1, 1), new DateOnly(2027, 1, 31), 1999m, null, null,
            issueNow: false, actorId: null).Value!;
        invoice.Status.Should().Be(TenantBillingInvoice.Draft);
        invoice.MarkPaid("UTR123", null).IsSuccess.Should().BeTrue();
        invoice.Status.Should().Be(TenantBillingInvoice.Paid);
        invoice.PaymentReference.Should().Be("UTR123");
        invoice.VoidInvoice(null).IsFailure.Should().BeTrue();
        invoice.MarkPaid(null, null).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void BillingInvoice_RejectsNegativeAmountAndBadPeriod()
    {
        TenantBillingInvoice.Create(Guid.NewGuid(), "INV-2", "STARTER",
            new DateOnly(2027, 2, 1), new DateOnly(2027, 1, 1), 100m, null, null, true, null)
            .IsFailure.Should().BeTrue();
        TenantBillingInvoice.Create(Guid.NewGuid(), "INV-3", "STARTER",
            new DateOnly(2027, 1, 1), new DateOnly(2027, 1, 31), -1m, null, null, true, null)
            .IsFailure.Should().BeTrue();
    }

    [Fact]
    public void UserInvite_AcceptableOnlyWhilePendingAndUnexpired()
    {
        var roleId = Guid.NewGuid();
        var invite = UserInvite.Create(Guid.NewGuid(), "A@Example.com", "A",
            new[] { roleId }, "hash", validDays: 7, actorId: null).Value!;
        invite.Email.Should().Be("a@example.com");
        invite.RoleIds.Should().ContainSingle().Which.Should().Be(roleId);
        invite.DeliveryStatus.Should().Be("NOT_CONFIGURED");
        invite.IsAcceptable(DateTimeOffset.UtcNow).Should().BeTrue();
        invite.IsAcceptable(DateTimeOffset.UtcNow.AddDays(8)).Should().BeFalse();
        invite.MarkAccepted(Guid.NewGuid());
        invite.IsAcceptable(DateTimeOffset.UtcNow).Should().BeFalse();
        invite.Revoke(null).IsFailure.Should().BeTrue();
    }
}
