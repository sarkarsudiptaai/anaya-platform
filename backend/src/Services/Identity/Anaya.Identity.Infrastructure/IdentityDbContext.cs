using Anaya.Identity.Application;
using Anaya.Identity.Application.Repositories;
using Anaya.Identity.Domain;
using Anaya.Shared.Kernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Anaya.Identity.Infrastructure;

/// <summary>
/// Maps to the existing tables created by sql/01_identity.sql plus
/// sql/01b_identity_auth.sql. The schema is managed by those SQL files
/// (Babi runs them); this context NEVER calls EnsureCreated or Migrate, and
/// there are no EF migrations in this service.
/// </summary>
public sealed class IdentityDbContext : DbContext, IIdentityDbContext, IUnitOfWork
{
    private readonly ITenantProvider _tenantProvider;

    public IdentityDbContext(DbContextOptions<IdentityDbContext> options, ITenantProvider tenantProvider)
        : base(options)
    {
        _tenantProvider = tenantProvider;
    }

    public DbSet<Tenant> Tenants => Set<Tenant>();
    public DbSet<Organisation> Organisations => Set<Organisation>();
    public DbSet<Region> Regions => Set<Region>();
    public DbSet<Store> Stores => Set<Store>();
    public DbSet<Register> Registers => Set<Register>();
    public DbSet<User> Users => Set<User>();
    public DbSet<Role> Roles => Set<Role>();
    public DbSet<Permission> Permissions => Set<Permission>();
    public DbSet<RolePermission> RolePermissions => Set<RolePermission>();
    public DbSet<UserRole> UserRoles => Set<UserRole>();
    public DbSet<UserStore> UserStores => Set<UserStore>();
    public DbSet<ApprovalLimit> ApprovalLimits => Set<ApprovalLimit>();
    public DbSet<UserIdentity> UserIdentities => Set<UserIdentity>();
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
    public DbSet<TenantSetting> TenantSettings => Set<TenantSetting>();
    public DbSet<TerminologyLabel> TerminologyLabels => Set<TerminologyLabel>();
    public DbSet<NumberingSeries> NumberingSeries => Set<NumberingSeries>();
    public DbSet<NumberingAllocation> NumberingAllocations => Set<NumberingAllocation>();
    public DbSet<ApprovalChain> ApprovalChains => Set<ApprovalChain>();
    public DbSet<ApprovalStep> ApprovalSteps => Set<ApprovalStep>();
    public DbSet<ApprovalRequest> ApprovalRequests => Set<ApprovalRequest>();
    public DbSet<ApprovalAction> ApprovalActions => Set<ApprovalAction>();
    public DbSet<WorkflowDefinition> WorkflowDefinitions => Set<WorkflowDefinition>();
    public DbSet<ReferenceCode> ReferenceCodes => Set<ReferenceCode>();
    public DbSet<TenantCalendar> TenantCalendars => Set<TenantCalendar>();
    public DbSet<FiscalPeriod> FiscalPeriods => Set<FiscalPeriod>();
    public DbSet<TenantTemplateApplication> TenantTemplateApplications => Set<TenantTemplateApplication>();
    public DbSet<PlatformConfigAudit> PlatformConfigAudits => Set<PlatformConfigAudit>();
    public DbSet<UserDataScope> UserDataScopes => Set<UserDataScope>();
    public DbSet<TenantBillingInvoice> TenantBillingInvoices => Set<TenantBillingInvoice>();
    public DbSet<UserInvite> UserInvites => Set<UserInvite>();
    public DbSet<OutboxEvent> OutboxEvents => Set<OutboxEvent>();
    public DbSet<InboxEvent> InboxEvents => Set<InboxEvent>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ConfigureTenant(modelBuilder.Entity<Tenant>());
        ConfigureOrganisation(modelBuilder.Entity<Organisation>());
        ConfigureRegion(modelBuilder.Entity<Region>());
        ConfigureStore(modelBuilder.Entity<Store>());
        ConfigureRegister(modelBuilder.Entity<Register>());
        ConfigureUser(modelBuilder.Entity<User>());
        ConfigureRole(modelBuilder.Entity<Role>());
        ConfigurePermission(modelBuilder.Entity<Permission>());
        ConfigureRolePermission(modelBuilder.Entity<RolePermission>());
        ConfigureUserRole(modelBuilder.Entity<UserRole>());
        ConfigureUserStore(modelBuilder.Entity<UserStore>());
        ConfigureApprovalLimit(modelBuilder.Entity<ApprovalLimit>());
        ConfigureUserIdentity(modelBuilder.Entity<UserIdentity>());
        ConfigureRefreshToken(modelBuilder.Entity<RefreshToken>());
        ConfigurePlatform(modelBuilder);
        ConfigureBillingInvoice(modelBuilder.Entity<TenantBillingInvoice>());
        ConfigureUserInvite(modelBuilder.Entity<UserInvite>());
        ConfigureOutbox(modelBuilder.Entity<OutboxEvent>());
        ConfigureInbox(modelBuilder.Entity<InboxEvent>());
    }

    public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        var now = DateTimeOffset.UtcNow;
        foreach (var entry in ChangeTracker.Entries())
        {
            if (entry.State == EntityState.Added)
            {
                if (entry.Entity is IHasTenant tenant && tenant.TenantId == Guid.Empty)
                {
                    tenant.TenantId = _tenantProvider.TenantId;
                }

                if (entry.Entity is IHasCreatedAt created)
                {
                    created.CreatedAt = now;
                }

                if (entry.Entity is IAuditable auditable)
                {
                    auditable.UpdatedAt = now;
                    auditable.Version = 1;
                }

                // Tenant is NOT IAuditable (it has no tenant_id — the row IS the
                // tenant), so its UpdatedAt/Version are stamped explicitly here.
                if (entry.Entity is Tenant newTenant)
                {
                    newTenant.UpdatedAt = now;
                    newTenant.Version = 1;
                }
            }
            else if (entry.State == EntityState.Modified)
            {
                if (entry.Entity is IAuditable modified)
                {
                    modified.UpdatedAt = now;
                    modified.Version++;
                }

                if (entry.Entity is Tenant modifiedTenant)
                {
                    modifiedTenant.UpdatedAt = now;
                    modifiedTenant.Version++;
                }
            }
        }

        return base.SaveChangesAsync(cancellationToken);
    }

    // Every entity except Tenant is tenant-scoped: the query filter applies
    // automatically, including outbox/inbox. The relay worker bypasses it with
    // IgnoreQueryFilters so it can publish events for all tenants, and the
    // login/refresh handlers bypass it to look up users and tokens before any
    // tenant is known. Tenant itself has NO tenant filter: the tenants table
    // has no tenant_id column, and reads of other tenants are gated by
    // authorization, not by a query filter.
    private void ConfigureAuditable<T>(EntityTypeBuilder<T> entity, string table)
        where T : class, IAuditable
        => ConfigureAuditable(entity, table, null);

    private void ConfigureAuditable<T>(EntityTypeBuilder<T> entity, string table, Action<TableBuilder>? tableConfig)
        where T : class, IAuditable
    {
        entity.ToTable(table, "identity", tb => tableConfig?.Invoke(tb));
        entity.HasKey("Id");
        entity.Property<Guid>("Id").HasColumnName("id").HasDefaultValueSql("gen_random_uuid()");
        entity.Property(e => e.TenantId).HasColumnName("tenant_id");
        entity.Property(e => e.CreatedAt).HasColumnName("created_at");
        entity.Property(e => e.UpdatedAt).HasColumnName("updated_at");
        entity.Property(e => e.CreatedBy).HasColumnName("created_by");
        entity.Property(e => e.UpdatedBy).HasColumnName("updated_by");
        entity.Property(e => e.Version).HasColumnName("version");
        entity.HasQueryFilter(e => e.TenantId == _tenantProvider.TenantId);
    }

    // Tenant-scoped rows that carry only created_at (no UpdatedAt / Version):
    // junction tables and refresh tokens.
    private void ConfigureTenantScoped<T>(EntityTypeBuilder<T> entity, string table, Action<TableBuilder>? tableConfig = null)
        where T : class, IHasTenant, IHasCreatedAt
    {
        entity.ToTable(table, "identity", tb => tableConfig?.Invoke(tb));
        entity.HasKey("Id");
        entity.Property<Guid>("Id").HasColumnName("id").HasDefaultValueSql("gen_random_uuid()");
        entity.Property(e => e.TenantId).HasColumnName("tenant_id");
        entity.Property(e => e.CreatedAt).HasColumnName("created_at");
        entity.HasQueryFilter(e => e.TenantId == _tenantProvider.TenantId);
    }

    private void ConfigureTenant(EntityTypeBuilder<Tenant> e)
    {
        // No tenant filter and no tenant_id column: the row IS the tenant.
        e.ToTable("tenants", "identity", tb => tb.HasCheckConstraint("CK_Tenants_Status", "status IN ('ACTIVE', 'SUSPENDED', 'TRIAL')"));
        e.HasKey("Id");
        e.Property<Guid>("Id").HasColumnName("id").HasDefaultValueSql("gen_random_uuid()");
        e.Property(x => x.Code).HasColumnName("code");
        e.Property(x => x.Name).HasColumnName("name");
        e.Property(x => x.Subdomain).HasColumnName("subdomain");
        e.Property(x => x.Status).HasColumnName("status");
        e.Property(x => x.PlanCode).HasColumnName("plan_code");
        e.Property(x => x.TrialEndsAt).HasColumnName("trial_ends_at");
        e.Property(x => x.BillingStatus).HasColumnName("billing_status");
        e.Property(x => x.CreatedAt).HasColumnName("created_at");
        e.Property(x => x.UpdatedAt).HasColumnName("updated_at");
        e.Property(x => x.CreatedBy).HasColumnName("created_by");
        e.Property(x => x.UpdatedBy).HasColumnName("updated_by");
        e.Property(x => x.Version).HasColumnName("version");
        e.HasIndex(x => x.Code).IsUnique();
        e.HasIndex(x => x.Subdomain).IsUnique();
        e.HasIndex(x => x.Status);
    }

    private void ConfigureOrganisation(EntityTypeBuilder<Organisation> e)
    {
        ConfigureAuditable(e, "organisations", tb => tb.HasCheckConstraint("CK_Organisations_Status", "status IN ('ACTIVE', 'INACTIVE')"));
        e.Property(x => x.LegalName).HasColumnName("legal_name");
        e.Property(x => x.Gstin).HasColumnName("gstin");
        e.Property(x => x.Pan).HasColumnName("pan");
        e.Property(x => x.Status).HasColumnName("status");
    }

    private void ConfigureRegion(EntityTypeBuilder<Region> e)
    {
        ConfigureAuditable(e, "regions");
        e.Property(x => x.OrganisationId).HasColumnName("organisation_id");
        e.Property(x => x.Code).HasColumnName("code");
        e.Property(x => x.Name).HasColumnName("name");
        e.HasOne<Organisation>()
            .WithMany()
            .HasForeignKey(x => x.OrganisationId)
            .OnDelete(DeleteBehavior.Restrict);
        e.HasIndex(x => new { x.TenantId, x.Code }).IsUnique();
        e.HasIndex(x => x.OrganisationId);
    }

    private void ConfigureStore(EntityTypeBuilder<Store> e)
    {
        ConfigureAuditable(e, "stores", tb =>
        {
            tb.HasCheckConstraint("CK_Stores_StoreType", "store_type IN ('HQ', 'STORE', 'WAREHOUSE')");
            tb.HasCheckConstraint("CK_Stores_Status", "status IN ('ACTIVE', 'INACTIVE')");
        });
        e.Property(x => x.RegionId).HasColumnName("region_id");
        e.Property(x => x.Code).HasColumnName("code");
        e.Property(x => x.Name).HasColumnName("name");
        // Domain names the property StoreTypeValue: the const StoreType ("STORE")
        // already occupies the StoreType name on the entity.
        e.Property(x => x.StoreTypeValue).HasColumnName("store_type");
        e.Property(x => x.Status).HasColumnName("status");
        e.HasOne<Region>()
            .WithMany()
            .HasForeignKey(x => x.RegionId)
            .OnDelete(DeleteBehavior.Restrict);
        e.Property(x => x.OpenedOn).HasColumnName("opened_on");
        e.Property(x => x.ClosedOn).HasColumnName("closed_on");
        e.Property(x => x.SellingAreaSqFt).HasColumnName("selling_area_sq_ft").HasColumnType("numeric(18,2)");
        e.HasIndex(x => new { x.TenantId, x.Code }).IsUnique();
        e.HasIndex(x => x.RegionId);
    }

    private void ConfigureRegister(EntityTypeBuilder<Register> e)
    {
        ConfigureAuditable(e, "registers", tb => tb.HasCheckConstraint("CK_Registers_Status", "status IN ('ACTIVE', 'INACTIVE')"));
        e.Property(x => x.StoreId).HasColumnName("store_id");
        e.Property(x => x.Code).HasColumnName("code");
        e.Property(x => x.Name).HasColumnName("name");
        e.Property(x => x.OpeningCash).HasColumnName("opening_cash").HasColumnType("numeric(18,2)");
        e.Property(x => x.Status).HasColumnName("status");
        e.HasOne<Store>()
            .WithMany()
            .HasForeignKey(x => x.StoreId)
            .OnDelete(DeleteBehavior.Restrict);
        e.HasIndex(x => new { x.TenantId, x.StoreId, x.Code }).IsUnique();
        e.HasIndex(x => x.StoreId);
    }

    private void ConfigureUser(EntityTypeBuilder<User> e)
    {
        ConfigureAuditable(e, "users", tb => tb.HasCheckConstraint("CK_Users_Status", "status IN ('ACTIVE', 'INACTIVE', 'INVITED')"));
        e.Property(x => x.Email).HasColumnName("email");
        e.Property(x => x.FullName).HasColumnName("full_name");
        e.Property(x => x.Phone).HasColumnName("phone");
        e.Property(x => x.Status).HasColumnName("status");
        // DDL: email is UNIQUE globally, not per tenant.
        e.HasIndex(x => x.Email).IsUnique();
    }

    private void ConfigureRole(EntityTypeBuilder<Role> e)
    {
        ConfigureAuditable(e, "roles");
        e.Property(x => x.Code).HasColumnName("code");
        e.Property(x => x.Name).HasColumnName("name");
        e.Property(x => x.Description).HasColumnName("description");
        e.HasIndex(x => new { x.TenantId, x.Code }).IsUnique();
    }

    private void ConfigurePermission(EntityTypeBuilder<Permission> e)
    {
        ConfigureAuditable(e, "permissions");
        e.Property(x => x.Code).HasColumnName("code");
        e.Property(x => x.Name).HasColumnName("name");
        e.Property(x => x.Module).HasColumnName("module");
        // 01b delta: code is UNIQUE per tenant, not globally.
        e.HasIndex(x => new { x.TenantId, x.Code }).IsUnique();
        e.HasIndex(x => x.Module);
    }

    private void ConfigureRolePermission(EntityTypeBuilder<RolePermission> e)
    {
        // Composite PK per DDL; Id is a plain column, and there is no updated_at / version.
        e.ToTable("role_permissions", "identity");
        e.HasKey(x => new { x.RoleId, x.PermissionId });
        e.Property(x => x.Id).HasColumnName("id").HasDefaultValueSql("gen_random_uuid()");
        e.Property(x => x.TenantId).HasColumnName("tenant_id");
        e.Property(x => x.RoleId).HasColumnName("role_id");
        e.Property(x => x.PermissionId).HasColumnName("permission_id");
        e.Property(x => x.CreatedAt).HasColumnName("created_at");
        e.HasOne<Role>()
            .WithMany()
            .HasForeignKey(x => x.RoleId)
            .OnDelete(DeleteBehavior.Restrict);
        e.HasOne<Permission>()
            .WithMany()
            .HasForeignKey(x => x.PermissionId)
            .OnDelete(DeleteBehavior.Restrict);
        e.HasQueryFilter(x => x.TenantId == _tenantProvider.TenantId);
        e.HasIndex(x => x.PermissionId);
    }

    private void ConfigureUserRole(EntityTypeBuilder<UserRole> e)
    {
        ConfigureTenantScoped(e, "user_roles");
        e.Property(x => x.UserId).HasColumnName("user_id");
        e.Property(x => x.RoleId).HasColumnName("role_id");
        e.HasOne<User>()
            .WithMany()
            .HasForeignKey(x => x.UserId)
            .OnDelete(DeleteBehavior.Restrict);
        e.HasOne<Role>()
            .WithMany()
            .HasForeignKey(x => x.RoleId)
            .OnDelete(DeleteBehavior.Restrict);
        e.HasIndex(x => new { x.UserId, x.RoleId }).IsUnique();
        e.HasIndex(x => x.UserId);
        e.HasIndex(x => x.RoleId);
    }

    private void ConfigureUserStore(EntityTypeBuilder<UserStore> e)
    {
        ConfigureTenantScoped(e, "user_stores");
        e.Property(x => x.UserId).HasColumnName("user_id");
        e.Property(x => x.StoreId).HasColumnName("store_id");
        e.HasOne<User>()
            .WithMany()
            .HasForeignKey(x => x.UserId)
            .OnDelete(DeleteBehavior.Restrict);
        e.HasOne<Store>()
            .WithMany()
            .HasForeignKey(x => x.StoreId)
            .OnDelete(DeleteBehavior.Restrict);
        e.HasIndex(x => new { x.UserId, x.StoreId }).IsUnique();
        e.HasIndex(x => x.UserId);
        e.HasIndex(x => x.StoreId);
    }

    private void ConfigureApprovalLimit(EntityTypeBuilder<ApprovalLimit> e)
    {
        ConfigureAuditable(e, "approval_limits");
        e.Property(x => x.RoleId).HasColumnName("role_id");
        e.Property(x => x.DocumentType).HasColumnName("document_type");
        e.Property(x => x.MaxAmount).HasColumnName("max_amount").HasColumnType("numeric(18,2)");
        e.Property(x => x.RequiresChecker).HasColumnName("requires_checker");
        e.HasOne<Role>()
            .WithMany()
            .HasForeignKey(x => x.RoleId)
            .OnDelete(DeleteBehavior.Restrict);
        e.HasIndex(x => new { x.TenantId, x.RoleId, x.DocumentType }).IsUnique();
        e.HasIndex(x => x.RoleId);
    }

    private void ConfigureUserIdentity(EntityTypeBuilder<UserIdentity> e)
    {
        ConfigureTenantScoped(e, "user_identities");
        e.Property(x => x.UserId).HasColumnName("user_id");
        e.Property(x => x.Provider).HasColumnName("provider");
        e.Property(x => x.Subject).HasColumnName("subject");
        e.HasOne<User>()
            .WithMany()
            .HasForeignKey(x => x.UserId)
            .OnDelete(DeleteBehavior.Restrict);
        e.HasIndex(x => new { x.Provider, x.Subject }).IsUnique();
        e.HasIndex(x => new { x.UserId, x.Provider }).IsUnique();
        e.HasIndex(x => x.UserId);
    }

    private void ConfigureRefreshToken(EntityTypeBuilder<RefreshToken> e)
    {
        ConfigureTenantScoped(e, "refresh_tokens");
        e.Property(x => x.UserId).HasColumnName("user_id");
        e.Property(x => x.TokenHash).HasColumnName("token_hash");
        e.Property(x => x.ExpiresAt).HasColumnName("expires_at");
        e.Property(x => x.RevokedAt).HasColumnName("revoked_at");
        e.Property(x => x.ReplacedByTokenId).HasColumnName("replaced_by_token_id");
        e.HasOne<User>()
            .WithMany()
            .HasForeignKey(x => x.UserId)
            .OnDelete(DeleteBehavior.Restrict);
        e.HasOne<RefreshToken>()
            .WithMany()
            .HasForeignKey(x => x.ReplacedByTokenId)
            .OnDelete(DeleteBehavior.Restrict);
        e.HasIndex(x => x.TokenHash).IsUnique();
        e.HasIndex(x => x.UserId);
    }


    // Slice 11 platform tables (sql/01_identity.sql Slice 11 block).
    private void ConfigurePlatform(ModelBuilder modelBuilder)
    {
        var setting = modelBuilder.Entity<TenantSetting>();
        ConfigureAuditable(setting, "tenant_settings");
        setting.Property(x => x.Key).HasColumnName("setting_key");
        setting.Property(x => x.Category).HasColumnName("category");
        setting.Property(x => x.ValueType).HasColumnName("value_type");
        setting.Property(x => x.Value).HasColumnName("setting_value");
        setting.Property(x => x.StoreId).HasColumnName("store_id");
        setting.Property(x => x.IsFeatureFlag).HasColumnName("is_feature_flag");
        setting.Property(x => x.Description).HasColumnName("description");
        setting.HasIndex(x => new { x.TenantId, x.Key, x.StoreId }).IsUnique();

        var label = modelBuilder.Entity<TerminologyLabel>();
        ConfigureAuditable(label, "terminology_labels");
        label.Property(x => x.LabelKey).HasColumnName("label_key");
        label.Property(x => x.Locale).HasColumnName("locale");
        label.Property(x => x.Label).HasColumnName("label");
        label.HasIndex(x => new { x.TenantId, x.LabelKey, x.Locale }).IsUnique();

        var series = modelBuilder.Entity<NumberingSeries>();
        ConfigureAuditable(series, "numbering_series");
        series.Property(x => x.DocumentType).HasColumnName("document_type");
        series.Property(x => x.StoreId).HasColumnName("store_id");
        series.Property(x => x.Prefix).HasColumnName("prefix");
        series.Property(x => x.Suffix).HasColumnName("suffix");
        series.Property(x => x.Padding).HasColumnName("padding");
        series.Property(x => x.ResetPolicy).HasColumnName("reset_policy");
        series.Property(x => x.PeriodKey).HasColumnName("period_key");
        series.Property(x => x.NextNumber).HasColumnName("next_number");
        series.Property(x => x.OfflineBlockSize).HasColumnName("offline_block_size");
        series.Property(x => x.IsActive).HasColumnName("is_active");
        series.Property(x => x.Version).IsConcurrencyToken();
        series.HasIndex(x => new { x.TenantId, x.DocumentType, x.StoreId }).IsUnique();

        var alloc = modelBuilder.Entity<NumberingAllocation>();
        ConfigureAuditable(alloc, "numbering_allocations");
        alloc.Property(x => x.SeriesId).HasColumnName("series_id");
        alloc.Property(x => x.DocumentType).HasColumnName("document_type");
        alloc.Property(x => x.StoreId).HasColumnName("store_id");
        alloc.Property(x => x.PeriodKey).HasColumnName("period_key");
        alloc.Property(x => x.FromNumber).HasColumnName("from_number");
        alloc.Property(x => x.ToNumber).HasColumnName("to_number");
        alloc.Property(x => x.UsedUpTo).HasColumnName("used_up_to");
        alloc.Property(x => x.Purpose).HasColumnName("purpose");
        alloc.Property(x => x.DeviceRef).HasColumnName("device_ref");
        alloc.HasIndex(x => new { x.TenantId, x.SeriesId, x.PeriodKey });

        var chain = modelBuilder.Entity<ApprovalChain>();
        ConfigureAuditable(chain, "approval_chains");
        chain.Property(x => x.DocumentType).HasColumnName("document_type");
        chain.Property(x => x.MinAmount).HasColumnName("min_amount").HasColumnType("numeric(18,2)");
        chain.Property(x => x.MaxAmount).HasColumnName("max_amount").HasColumnType("numeric(18,2)");
        chain.Property(x => x.Mode).HasColumnName("mode");
        chain.Property(x => x.SlaHours).HasColumnName("sla_hours");
        chain.Property(x => x.IsActive).HasColumnName("is_active");

        var step = modelBuilder.Entity<ApprovalStep>();
        ConfigureAuditable(step, "approval_steps");
        step.Property(x => x.ChainId).HasColumnName("chain_id");
        step.Property(x => x.Sequence).HasColumnName("sequence");
        step.Property(x => x.RoleCode).HasColumnName("role_code");
        step.Property(x => x.PermissionCode).HasColumnName("permission_code");
        step.HasIndex(x => new { x.TenantId, x.ChainId, x.Sequence }).IsUnique();

        var req = modelBuilder.Entity<ApprovalRequest>();
        ConfigureAuditable(req, "approval_requests");
        req.Property(x => x.ChainId).HasColumnName("chain_id");
        req.Property(x => x.DocumentType).HasColumnName("document_type");
        req.Property(x => x.DocumentId).HasColumnName("document_id");
        req.Property(x => x.Amount).HasColumnName("amount").HasColumnType("numeric(18,2)");
        req.Property(x => x.RequestedBy).HasColumnName("requested_by");
        req.Property(x => x.Status).HasColumnName("status");
        req.Property(x => x.Mode).HasColumnName("mode");
        req.Property(x => x.CurrentStep).HasColumnName("current_step");
        req.Property(x => x.TotalSteps).HasColumnName("total_steps");
        req.Property(x => x.DueAt).HasColumnName("due_at");
        req.Property(x => x.DelegateToUserId).HasColumnName("delegate_to_user_id");
        req.Property(x => x.Reason).HasColumnName("reason");
        req.Property(x => x.Version).IsConcurrencyToken();
        req.HasIndex(x => new { x.TenantId, x.Status, x.DueAt });

        var act = modelBuilder.Entity<ApprovalAction>();
        ConfigureAuditable(act, "approval_actions");
        act.Property(x => x.RequestId).HasColumnName("request_id");
        act.Property(x => x.StepSequence).HasColumnName("step_sequence");
        act.Property(x => x.ActorId).HasColumnName("actor_id");
        act.Property(x => x.Decision).HasColumnName("decision");
        act.Property(x => x.Reason).HasColumnName("reason");
        act.Property(x => x.WasDelegated).HasColumnName("was_delegated");

        var wf = modelBuilder.Entity<WorkflowDefinition>();
        ConfigureAuditable(wf, "workflow_definitions");
        wf.Property(x => x.DocumentType).HasColumnName("document_type");
        wf.Property(x => x.VersionNo).HasColumnName("version_no");
        wf.Property(x => x.Status).HasColumnName("status");
        wf.Property(x => x.DefinitionJson).HasColumnName("definition_json").HasColumnType("jsonb");
        wf.HasIndex(x => new { x.TenantId, x.DocumentType, x.VersionNo }).IsUnique();

        var rc = modelBuilder.Entity<ReferenceCode>();
        ConfigureAuditable(rc, "reference_codes");
        rc.Property(x => x.ListCode).HasColumnName("list_code");
        rc.Property(x => x.Code).HasColumnName("code");
        rc.Property(x => x.Label).HasColumnName("label");
        rc.Property(x => x.SortOrder).HasColumnName("sort_order");
        rc.Property(x => x.IsActive).HasColumnName("is_active");
        rc.Property(x => x.IsSystem).HasColumnName("is_system");
        rc.HasIndex(x => new { x.TenantId, x.ListCode, x.Code }).IsUnique();

        var cal = modelBuilder.Entity<TenantCalendar>();
        ConfigureAuditable(cal, "tenant_calendars");
        cal.Property(x => x.FiscalYearStartMonth).HasColumnName("fiscal_year_start_month");
        cal.Property(x => x.CurrencyCode).HasColumnName("currency_code");
        cal.Property(x => x.RoundingPlaces).HasColumnName("rounding_places");
        cal.Property(x => x.RoundingMode).HasColumnName("rounding_mode");
        cal.Property(x => x.TimeZoneId).HasColumnName("time_zone_id");
        cal.Property(x => x.LanguageCode).HasColumnName("language_code");
        cal.Property(x => x.PeriodLockDate).HasColumnName("period_lock_date");
        cal.HasIndex(x => x.TenantId).IsUnique();

        var fp = modelBuilder.Entity<FiscalPeriod>();
        ConfigureAuditable(fp, "fiscal_periods");
        fp.Property(x => x.Code).HasColumnName("code");
        fp.Property(x => x.StartsOn).HasColumnName("starts_on");
        fp.Property(x => x.EndsOn).HasColumnName("ends_on");
        fp.Property(x => x.Status).HasColumnName("status");
        fp.HasIndex(x => new { x.TenantId, x.Code }).IsUnique();

        var app = modelBuilder.Entity<TenantTemplateApplication>();
        ConfigureAuditable(app, "tenant_template_applications");
        app.Property(x => x.TemplateCode).HasColumnName("template_code");
        app.Property(x => x.TemplateVersion).HasColumnName("template_version");
        app.Property(x => x.AppliedBy).HasColumnName("applied_by");
        app.Property(x => x.Summary).HasColumnName("summary");

        var audit = modelBuilder.Entity<PlatformConfigAudit>();
        ConfigureAuditable(audit, "platform_config_audit");
        audit.Property(x => x.EntityType).HasColumnName("entity_type");
        audit.Property(x => x.EntityKey).HasColumnName("entity_key");
        audit.Property(x => x.Action).HasColumnName("action");
        audit.Property(x => x.ActorId).HasColumnName("actor_id");
        audit.Property(x => x.BeforeValue).HasColumnName("before_value");
        audit.Property(x => x.AfterValue).HasColumnName("after_value");

        var scope = modelBuilder.Entity<UserDataScope>();
        ConfigureAuditable(scope, "user_data_scopes");
        scope.Property(x => x.UserId).HasColumnName("user_id");
        scope.Property(x => x.ScopeType).HasColumnName("scope_type");
        scope.Property(x => x.ScopeId).HasColumnName("scope_id");
        scope.HasIndex(x => new { x.TenantId, x.UserId, x.ScopeType, x.ScopeId }).IsUnique();
    }

    // Owner-console billing: TenantId is the BILLED tenant, so NO query
    // filter (like Tenant) — reads cross tenants behind platform.owner.
    private void ConfigureBillingInvoice(EntityTypeBuilder<TenantBillingInvoice> e)
    {
        e.ToTable("tenant_billing_invoices", "identity", tb =>
            tb.HasCheckConstraint("CK_TenantBillingInvoices_Status",
                "status IN ('DRAFT', 'ISSUED', 'PAID', 'VOID')"));
        e.HasKey(x => x.Id);
        e.Property(x => x.Id).HasColumnName("id").HasDefaultValueSql("gen_random_uuid()");
        e.Property(x => x.TenantId).HasColumnName("tenant_id");
        e.Property(x => x.InvoiceNumber).HasColumnName("invoice_number");
        e.Property(x => x.PlanCode).HasColumnName("plan_code");
        e.Property(x => x.PeriodStart).HasColumnName("period_start");
        e.Property(x => x.PeriodEnd).HasColumnName("period_end");
        e.Property(x => x.Amount).HasColumnName("amount").HasColumnType("numeric(14,2)");
        e.Property(x => x.Currency).HasColumnName("currency");
        e.Property(x => x.Status).HasColumnName("status");
        e.Property(x => x.IssuedAt).HasColumnName("issued_at");
        e.Property(x => x.PaidAt).HasColumnName("paid_at");
        e.Property(x => x.PaymentReference).HasColumnName("payment_reference");
        e.Property(x => x.Notes).HasColumnName("notes");
        e.Property(x => x.CreatedAt).HasColumnName("created_at");
        e.Property(x => x.UpdatedAt).HasColumnName("updated_at");
        e.Property(x => x.CreatedBy).HasColumnName("created_by");
        e.Property(x => x.UpdatedBy).HasColumnName("updated_by");
        e.Property(x => x.Version).HasColumnName("version");
        e.HasIndex(x => x.InvoiceNumber).IsUnique();
        e.HasIndex(x => new { x.TenantId, x.Status });
    }

    // Invites are tenant-scoped for admin reads; anonymous accept bypasses
    // the filter by token hash (see AcceptInviteCommandHandler).
    private void ConfigureUserInvite(EntityTypeBuilder<UserInvite> e)
    {
        ConfigureAuditable(e, "user_invites", tb =>
            tb.HasCheckConstraint("CK_UserInvites_Status",
                "status IN ('PENDING', 'ACCEPTED', 'REVOKED', 'EXPIRED')"));
        e.Property(x => x.Email).HasColumnName("email");
        e.Property(x => x.FullName).HasColumnName("full_name");
        e.Property(x => x.RoleIdsCsv).HasColumnName("role_ids_csv");
        e.Property(x => x.TokenHash).HasColumnName("token_hash");
        e.Property(x => x.Status).HasColumnName("status");
        e.Property(x => x.ExpiresAt).HasColumnName("expires_at");
        e.Property(x => x.AcceptedAt).HasColumnName("accepted_at");
        e.Property(x => x.AcceptedUserId).HasColumnName("accepted_user_id");
        e.Property(x => x.DeliveryStatus).HasColumnName("delivery_status");
        e.HasIndex(x => x.TokenHash).IsUnique();
        e.HasIndex(x => new { x.TenantId, x.Email, x.Status });
    }

    private void ConfigureOutbox(EntityTypeBuilder<OutboxEvent> e)
    {
        e.ToTable("outbox_events", "identity", tb => tb.HasCheckConstraint("CK_OutboxEvents_Status", "status IN ('PENDING', 'PUBLISHED', 'FAILED')"));
        e.HasKey(x => x.Id);
        e.Property(x => x.Id).HasColumnName("id").HasDefaultValueSql("gen_random_uuid()");
        e.Property(x => x.TenantId).HasColumnName("tenant_id");
        e.Property(x => x.AggregateType).HasColumnName("aggregate_type");
        e.Property(x => x.AggregateId).HasColumnName("aggregate_id");
        e.Property(x => x.EventType).HasColumnName("event_type");
        e.Property(x => x.Payload).HasColumnName("payload").HasColumnType("jsonb");
        e.Property(x => x.OccurredAt).HasColumnName("occurred_at");
        e.Property(x => x.PublishedAt).HasColumnName("published_at");
        e.Property(x => x.Status).HasColumnName("status");
        e.HasQueryFilter(x => x.TenantId == _tenantProvider.TenantId);
        e.HasIndex(x => x.Status);
        e.HasIndex(x => new { x.AggregateType, x.AggregateId });
    }

    private void ConfigureInbox(EntityTypeBuilder<InboxEvent> e)
    {
        e.ToTable("inbox_events", "identity", tb => tb.HasCheckConstraint("CK_InboxEvents_Status", "status IN ('RECEIVED', 'PROCESSED', 'FAILED')"));
        e.HasKey(x => x.EventId);
        e.Property(x => x.EventId).HasColumnName("event_id");
        e.Property(x => x.TenantId).HasColumnName("tenant_id");
        e.Property(x => x.ReceivedAt).HasColumnName("received_at");
        e.Property(x => x.ProcessedAt).HasColumnName("processed_at");
        e.Property(x => x.Status).HasColumnName("status");
        e.HasQueryFilter(x => x.TenantId == _tenantProvider.TenantId);
        e.HasIndex(x => x.Status);
    }
}
