using Anaya.Identity.Domain;
using FluentAssertions;
using Xunit;

namespace Anaya.Identity.Tests;

/// <summary>
/// Pure unit tests for the Identity domain factories and the permission seed
/// catalog. No database needed.
///
/// Factory surface VERIFIED against Anaya.Identity.Domain (read 2026-11-21 —
/// every factory takes its tenant id first and assigns its own Guid id):
///   Tenant.Create(string code, string name, string? subdomain)
///     : Result&lt;Tenant&gt; — status defaults TRIAL (signup state), not ACTIVE.
///   User.Create(Guid tenantId, string email, string? fullName,
///     string? phone, string status = Active) : Result&lt;User&gt; —
///     rejects blank email and email without '@'.
///   Role.Create(Guid tenantId, string code, string name, string? description)
///     : Result&lt;Role&gt;
///   Permission.Create(Guid tenantId, string code, string name, string? module)
///     : Result&lt;Permission&gt;
///   UserIdentity.Create(Guid tenantId, Guid userId, string provider,
///     string subject) : Result&lt;UserIdentity&gt; — links a local user to one
///     external OAuth identity; provider and subject are required, the
///     subject is the stable key (emails can change at the provider).
///     No password of any kind is stored here — or anywhere on this
///     platform; authentication is delegated to the provider.
///   RefreshToken.Create(Guid tenantId, Guid userId, string tokenHash,
///     DateTimeOffset expiresAt) : Result&lt;RefreshToken&gt;
///   PermissionCatalog.All : IReadOnlyList&lt;string&gt; — the seed codes.
///   PermissionCatalog.StandardRoles
///     : IReadOnlyList&lt;StandardRoleDefinition(Code, Name, Permissions)&gt;.
///   PermissionCatalog.OwnerPermissions / StoreManagerPermissions /
///     CashierPermissions / StockKeeperPermissions : the v1 role mappings.
///
/// RESOLVED BLUEPRINT DISCREPANCY — the catalog has 38 codes, not the 36
/// the blueprint (§8) claims. The blueprint's own module list has 16 modules
/// (catalog, pricing, procurement, production, inventory, warehouse, pos,
/// orders, returns, customer, finance, gst, planning, exceptions, reporting,
/// integration) — 16 x 2 = 32 + 6 identity.*.manage = 38 — and the Domain
/// build seeds exactly that list. The blueprint's "36 codes / (30 codes) /
/// 15 modules" is stale arithmetic. These tests assert 38, the behaviour of
/// the code as built; if the platform decision is 36 after all, two module
/// codes must be named and dropped from the catalog (and from
/// StoreManagerPermissions, which is 38 − 4 = 34).
/// </summary>
public sealed class DomainTests
{
    private static readonly Guid TenantId = Guid.NewGuid();

    [Fact]
    public void Tenant_Create_WithBlankCode_FailsValidation()
    {
        var result = Tenant.Create("", "Anaya Living", null);

        result.IsFailure.Should().BeTrue();
        result.Error.Should().NotBeNull();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public void Tenant_Create_WithBlankName_FailsValidation()
    {
        var result = Tenant.Create("ANAYA", "   ", null);

        result.IsFailure.Should().BeTrue();
        result.Error.Should().NotBeNull();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public void Tenant_Create_WithValidInput_SucceedsAsTrial()
    {
        var result = Tenant.Create("ANAYA", "Anaya Living", "anaya");

        result.IsSuccess.Should().BeTrue();
        result.Value!.Code.Should().Be("ANAYA");
        result.Value!.Name.Should().Be("Anaya Living");
        result.Value!.Subdomain.Should().Be("anaya");
        // New tenants start as TRIAL: the signup command carries no status.
        result.Value!.Status.Should().Be(Tenant.Trial);
    }

    [Fact]
    public void User_Create_WithBlankEmail_FailsValidation()
    {
        var result = User.Create(TenantId, "   ", "Admin User", null);

        result.IsFailure.Should().BeTrue();
        result.Error.Should().NotBeNull();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public void User_Create_WithInvalidEmail_FailsValidation()
    {
        var result = User.Create(TenantId, "not-an-email", "Admin User", null);

        result.IsFailure.Should().BeTrue();
        result.Error.Should().NotBeNull();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public void User_Create_WithValidInput_SucceedsAndIsActive()
    {
        var result = User.Create(TenantId, "admin@anaya.local", "Admin User", "9876543210");

        result.IsSuccess.Should().BeTrue();
        result.Value!.TenantId.Should().Be(TenantId);
        result.Value!.Email.Should().Be("admin@anaya.local");
        result.Value!.FullName.Should().Be("Admin User");
        result.Value!.Phone.Should().Be("9876543210");
        result.Value!.Status.Should().Be(User.Active);
    }

    [Fact]
    public void Role_Create_WithBlankCode_FailsValidation()
    {
        var result = Role.Create(TenantId, "", "Owner", null);

        result.IsFailure.Should().BeTrue();
        result.Error.Should().NotBeNull();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public void Role_Create_WithValidInput_Succeeds()
    {
        var result = Role.Create(TenantId, "OWNER", "Owner", "Full access to the tenant");

        result.IsSuccess.Should().BeTrue();
        result.Value!.TenantId.Should().Be(TenantId);
        result.Value!.Code.Should().Be("OWNER");
        result.Value!.Name.Should().Be("Owner");
    }

    [Fact]
    public void Permission_Create_WithBlankCode_FailsValidation()
    {
        var result = Permission.Create(TenantId, "", "Manage users", "identity");

        result.IsFailure.Should().BeTrue();
        result.Error.Should().NotBeNull();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public void PermissionCatalog_Has97Codes_AllDistinct()
    {
        PermissionCatalog.All.Should().HaveCount(97);
        PermissionCatalog.All.Distinct().Should().HaveCount(97);
    }

    [Fact]
    public void PermissionCatalog_StandardRoles_HasFourDefinitions()
    {
        PermissionCatalog.StandardRoles.Should().HaveCount(4);
        PermissionCatalog.StandardRoles.Select(r => r.Code).Should().BeEquivalentTo(
            PermissionCatalog.OwnerCode,
            PermissionCatalog.StoreManagerCode,
            PermissionCatalog.CashierCode,
            PermissionCatalog.StockKeeperCode);
    }

    [Fact]
    public void PermissionCatalog_Owner_HasAllCodes()
    {
        PermissionCatalog.OwnerPermissions.Should().BeEquivalentTo(PermissionCatalog.All);
        PermissionCatalog.StandardRoles
            .Single(r => r.Code == PermissionCatalog.OwnerCode).Permissions
            .Should().BeEquivalentTo(PermissionCatalog.All);
    }

    [Fact]
    public void PermissionCatalog_StoreManager_ExcludesIdentityManageExceptStores()
    {
        var storeManager = PermissionCatalog.StoreManagerPermissions;

        // All except the four identity.*.manage codes other than stores.
        storeManager.Should().HaveCount(77);
        storeManager.Should().Contain("identity.stores.manage");
        storeManager.Should().Contain("identity.approval-limits.manage");
        storeManager.Should().Contain("catalog.read");
        storeManager.Should().NotContain("identity.tenants.manage");
        storeManager.Should().NotContain("identity.users.manage");
        storeManager.Should().NotContain("identity.roles.manage");
        storeManager.Should().NotContain("identity.permissions.manage");
    }

    [Fact]
    public void PermissionCatalog_Cashier_CanSellButNotVoidOrClose()
    {
        // Slice 3 S-E2.2: granular POS permissions.
        PermissionCatalog.CashierPermissions.Should().BeEquivalentTo(
            "pos.read", "pos.sell", "pos.day.open", "pos.sync.write",
            "pos.hold", "pos.drawer", "pos.handheld.read", "pos.label.print",
            "orders.read",
            "returns.read", "returns.write",
            // Slice 10 till customer actions (never merge/privacy/adjust).
            "customer.read", "customer.quick-create", "customer.consent.write",
            "customer.loyalty.redeem", "customer.coupon.redeem",
            "customer.credit.transact",
            "inventory.read",
            "catalog.read");
        PermissionCatalog.CashierPermissions.Should().NotContain("customer.merge");
        PermissionCatalog.CashierPermissions.Should().NotContain("customer.privacy.manage");
        PermissionCatalog.CashierPermissions.Should().NotContain("customer.credit.manage");
        PermissionCatalog.CashierPermissions.Should().NotContain("pos.void");
        PermissionCatalog.CashierPermissions.Should().NotContain("pos.day.close");
        PermissionCatalog.CashierPermissions.Should().NotContain("pos.sync.resolve");
        // Slice 10 Part B: attach-after-completion is manager-gated.
        PermissionCatalog.CashierPermissions.Should().NotContain("pos.customer.attach");
        PermissionCatalog.StoreManagerPermissions.Should().Contain("pos.customer.attach");
    }

    [Fact]
    public void PermissionCatalog_StockKeeper_HasExpectedCodes()
    {
        PermissionCatalog.StockKeeperPermissions.Should().BeEquivalentTo(
            "inventory.read", "inventory.write", "inventory.valuation.read",
            "warehouse.read", "warehouse.write",
            "catalog.read",
            "procurement.read",
            "production.read",
            "pos.handheld.read", "pos.handheld.manage", "pos.label.print");
    }

    [Fact]
    public void UserIdentity_Create_WithBlankProvider_FailsValidation()
    {
        var userId = Guid.NewGuid();

        var result = UserIdentity.Create(TenantId, userId, "   ", "google-sub-1");

        result.IsFailure.Should().BeTrue();
        result.Error.Should().NotBeNull();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public void UserIdentity_Create_WithBlankSubject_FailsValidation()
    {
        var userId = Guid.NewGuid();

        var result = UserIdentity.Create(TenantId, userId, "google", "   ");

        result.IsFailure.Should().BeTrue();
        result.Error.Should().NotBeNull();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public void UserIdentity_Create_WithValidInput_SucceedsAsLink()
    {
        var userId = Guid.NewGuid();

        var result = UserIdentity.Create(TenantId, userId, "google", "google-sub-1");

        result.IsSuccess.Should().BeTrue();
        result.Value!.TenantId.Should().Be(TenantId);
        result.Value!.UserId.Should().Be(userId);
        result.Value!.Provider.Should().Be("google");
        result.Value!.Subject.Should().Be("google-sub-1");
        result.Value!.Id.Should().NotBe(Guid.Empty);
    }

    [Fact]
    public void RefreshToken_Create_WithValidInput_SucceedsUnrevoked()
    {
        var userId = Guid.NewGuid();
        var expiresAt = DateTimeOffset.UtcNow.AddDays(7);

        var result = RefreshToken.Create(TenantId, userId, "sha256-hex-hash", expiresAt);

        result.IsSuccess.Should().BeTrue();
        result.Value!.TenantId.Should().Be(TenantId);
        result.Value!.UserId.Should().Be(userId);
        result.Value!.TokenHash.Should().Be("sha256-hex-hash");
        result.Value!.ExpiresAt.Should().Be(expiresAt);
        result.Value!.RevokedAt.Should().BeNull();
        result.Value!.ReplacedByTokenId.Should().BeNull();
        result.Value!.IsRevoked.Should().BeFalse();
    }
}
