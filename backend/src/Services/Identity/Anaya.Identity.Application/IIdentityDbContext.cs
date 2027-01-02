using Anaya.Identity.Domain;
using Anaya.Shared.Kernel;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Identity.Application;

/// <summary>
/// The slice of the identity DbContext the application handlers need.
/// Defined here (not in Infrastructure) so Application never references Infrastructure:
/// the concrete <c>IdentityDbContext</c> implements this interface, and an
/// Application -&gt; Infrastructure project reference would be circular.
/// </summary>
public interface IIdentityDbContext
{
    DbSet<Tenant> Tenants { get; }
    DbSet<Organisation> Organisations { get; }
    DbSet<Region> Regions { get; }
    DbSet<Store> Stores { get; }
    DbSet<Register> Registers { get; }
    DbSet<User> Users { get; }
    DbSet<Role> Roles { get; }
    DbSet<Permission> Permissions { get; }
    DbSet<RolePermission> RolePermissions { get; }
    DbSet<UserRole> UserRoles { get; }
    DbSet<UserStore> UserStores { get; }
    DbSet<ApprovalLimit> ApprovalLimits { get; }
    DbSet<UserIdentity> UserIdentities { get; }
    DbSet<RefreshToken> RefreshTokens { get; }
    // Slice 11 platform (E9).
    DbSet<TenantSetting> TenantSettings { get; }
    DbSet<TerminologyLabel> TerminologyLabels { get; }
    DbSet<NumberingSeries> NumberingSeries { get; }
    DbSet<NumberingAllocation> NumberingAllocations { get; }
    DbSet<ApprovalChain> ApprovalChains { get; }
    DbSet<ApprovalStep> ApprovalSteps { get; }
    DbSet<ApprovalRequest> ApprovalRequests { get; }
    DbSet<ApprovalAction> ApprovalActions { get; }
    DbSet<WorkflowDefinition> WorkflowDefinitions { get; }
    DbSet<ReferenceCode> ReferenceCodes { get; }
    DbSet<TenantCalendar> TenantCalendars { get; }
    DbSet<FiscalPeriod> FiscalPeriods { get; }
    DbSet<TenantTemplateApplication> TenantTemplateApplications { get; }
    DbSet<PlatformConfigAudit> PlatformConfigAudits { get; }
    DbSet<UserDataScope> UserDataScopes { get; }
    // Owner console + invites (2027-01-02 GTM slice). Billing invoices are
    // NOT tenant-filtered (billed tenant != caller tenant); invites are.
    DbSet<TenantBillingInvoice> TenantBillingInvoices { get; }
    DbSet<UserInvite> UserInvites { get; }
    DbSet<OutboxEvent> OutboxEvents { get; }
    DbSet<InboxEvent> InboxEvents { get; }

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}
