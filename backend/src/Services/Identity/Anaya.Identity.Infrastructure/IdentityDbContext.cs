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
