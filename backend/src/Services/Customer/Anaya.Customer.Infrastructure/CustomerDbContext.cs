using Anaya.Customer.Application;
using Anaya.Customer.Application.Repositories;
using Anaya.Customer.Domain;
using Anaya.Shared.Kernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Anaya.Customer.Infrastructure;

/// <summary>
/// Maps to the existing tables created by sql/11_customer.sql. The schema is managed
/// by those SQL files (Babi runs them); this context NEVER calls EnsureCreated or
/// Migrate, and there are no EF migrations in this service.
///
/// Cross-service references (pos.sales) are plain uuid columns with no FK. The
/// in-service FKs are customers ← loyalty_accounts / customer_addresses and
/// loyalty_accounts ← loyalty_transactions.
///
/// Every entity uses ConfigureAuditable except LoyaltyTransaction, which is
/// append-only (IHasTenant + IHasCreatedAt only — the table has no updated_at /
/// version columns) and is mapped with ConfigureAppendOnly instead. No table has
/// a database-generated column.
///
/// NOTE: the entity <c>Customer</c> collides with the namespace
/// <c>Anaya.Customer</c> (CS0118 — the Warehouse lesson), so it is qualified as
/// <c>Domain.Customer</c> everywhere in this project. The D-3 customer identity
/// decision is deferred to Phase 5: identity_key_type defaults to PHONE and the
/// customer master is structure only until then (see sql/11_customer.sql).
/// </summary>
public sealed class CustomerDbContext : DbContext, ICustomerDbContext, IUnitOfWork
{
    private readonly ITenantProvider _tenantProvider;

    public CustomerDbContext(DbContextOptions<CustomerDbContext> options, ITenantProvider tenantProvider)
        : base(options)
    {
        _tenantProvider = tenantProvider;
    }

    public DbSet<Domain.Customer> Customers => Set<Domain.Customer>();
    public DbSet<LoyaltyAccount> LoyaltyAccounts => Set<LoyaltyAccount>();
    public DbSet<LoyaltyTransaction> LoyaltyTransactions => Set<LoyaltyTransaction>();
    public DbSet<LoyaltyTier> LoyaltyTiers => Set<LoyaltyTier>();
    public DbSet<CustomerAddress> CustomerAddresses => Set<CustomerAddress>();
    public DbSet<OutboxEvent> OutboxEvents => Set<OutboxEvent>();
    public DbSet<InboxEvent> InboxEvents => Set<InboxEvent>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ConfigureCustomer(modelBuilder.Entity<Domain.Customer>());
        ConfigureLoyaltyAccount(modelBuilder.Entity<LoyaltyAccount>());
        ConfigureLoyaltyTransaction(modelBuilder.Entity<LoyaltyTransaction>());
        ConfigureLoyaltyTier(modelBuilder.Entity<LoyaltyTier>());
        ConfigureCustomerAddress(modelBuilder.Entity<CustomerAddress>());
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
            }
            else if (entry.State == EntityState.Modified)
            {
                if (entry.Entity is IAuditable modified)
                {
                    modified.UpdatedAt = now;
                    modified.Version++;
                }
            }
        }

        return base.SaveChangesAsync(cancellationToken);
    }

    // Every entity is tenant-scoped: the query filter applies automatically, including
    // outbox/inbox. The relay worker bypasses it with IgnoreQueryFilters so it can
    // publish events for all tenants.
    private void ConfigureAuditable<T>(EntityTypeBuilder<T> entity, string table)
        where T : class, IAuditable
        => ConfigureAuditable(entity, table, null);

    private void ConfigureAuditable<T>(EntityTypeBuilder<T> entity, string table, Action<TableBuilder>? tableConfig)
        where T : class, IAuditable
    {
        entity.ToTable(table, "customer", tb => tableConfig?.Invoke(tb));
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

    private void ConfigureAppendOnly<T>(EntityTypeBuilder<T> entity, string table)
        where T : class, IHasTenant, IHasCreatedAt
        => ConfigureAppendOnly(entity, table, null);

    private void ConfigureAppendOnly<T>(EntityTypeBuilder<T> entity, string table, Action<TableBuilder>? tableConfig)
        where T : class, IHasTenant, IHasCreatedAt
    {
        entity.ToTable(table, "customer", tb => tableConfig?.Invoke(tb));
        entity.HasKey("Id");
        entity.Property<Guid>("Id").HasColumnName("id").HasDefaultValueSql("gen_random_uuid()");
        entity.Property(e => e.TenantId).HasColumnName("tenant_id");
        entity.Property(e => e.CreatedAt).HasColumnName("created_at");
        entity.HasQueryFilter(e => e.TenantId == _tenantProvider.TenantId);
    }

    private void ConfigureCustomer(EntityTypeBuilder<Domain.Customer> e)
    {
        ConfigureAuditable(e, "customers", tb =>
            tb.HasCheckConstraint("CK_Customers_Status", "status IN ('ACTIVE', 'INACTIVE')"));
        e.Property(x => x.Code).HasColumnName("code");
        e.Property(x => x.FullName).HasColumnName("full_name");
        e.Property(x => x.Phone).HasColumnName("phone");
        e.Property(x => x.Email).HasColumnName("email");
        e.Property(x => x.IdentityKeyType).HasColumnName("identity_key_type");
        e.Property(x => x.Status).HasColumnName("status");
        // DDL: code is UNIQUE per tenant (not globally).
        e.HasIndex(x => new { x.TenantId, x.Code }).IsUnique();
        e.HasIndex(x => x.TenantId);
        e.HasIndex(x => x.Phone);
        e.HasIndex(x => x.Email);
        e.HasIndex(x => x.Status);
    }

    private void ConfigureLoyaltyAccount(EntityTypeBuilder<LoyaltyAccount> e)
    {
        ConfigureAuditable(e, "loyalty_accounts");
        e.Property(x => x.CustomerId).HasColumnName("customer_id");
        e.Property(x => x.PointsBalance).HasColumnName("points_balance");
        e.Property(x => x.Tier).HasColumnName("tier");
        e.Property(x => x.EnrolledAt).HasColumnName("enrolled_at");
        e.HasOne<Domain.Customer>()
            .WithMany()
            .HasForeignKey(x => x.CustomerId)
            .OnDelete(DeleteBehavior.Restrict);
        e.HasIndex(x => x.CustomerId).IsUnique();
        e.HasIndex(x => x.TenantId);
    }

    /// <summary>
    /// Append-only points history: IHasTenant + IHasCreatedAt only. No updated_at /
    /// version columns exist in the table, so this must NOT use ConfigureAuditable.
    /// Rows are never updated or deleted; a correction is a new ADJUST transaction.
    /// </summary>
    private void ConfigureLoyaltyTransaction(EntityTypeBuilder<LoyaltyTransaction> e)
    {
        ConfigureAppendOnly(e, "loyalty_transactions", tb =>
            tb.HasCheckConstraint("CK_LoyaltyTransactions_TxnType", "txn_type IN ('EARN', 'REDEEM', 'ADJUST')"));
        e.Property(x => x.LoyaltyAccountId).HasColumnName("loyalty_account_id");
        e.Property(x => x.SaleId).HasColumnName("sale_id");
        e.Property(x => x.PointsDelta).HasColumnName("points_delta");
        e.Property(x => x.TxnType).HasColumnName("txn_type");
        e.HasOne<LoyaltyAccount>()
            .WithMany()
            .HasForeignKey(x => x.LoyaltyAccountId)
            .OnDelete(DeleteBehavior.Restrict);
        e.HasIndex(x => x.LoyaltyAccountId);
        e.HasIndex(x => x.SaleId);
        e.HasIndex(x => x.TenantId);
    }

    private void ConfigureLoyaltyTier(EntityTypeBuilder<LoyaltyTier> e)
    {
        ConfigureAuditable(e, "loyalty_tiers");
        e.Property(x => x.Name).HasColumnName("name");
        e.Property(x => x.MinPoints).HasColumnName("min_points");
        e.Property(x => x.Multiplier).HasColumnName("multiplier").HasColumnType("numeric(3,2)");
        e.HasIndex(x => x.TenantId);
        e.HasIndex(x => x.Name);
    }

    private void ConfigureCustomerAddress(EntityTypeBuilder<CustomerAddress> e)
    {
        ConfigureAuditable(e, "customer_addresses", tb =>
            tb.HasCheckConstraint("CK_CustomerAddresses_AddressType", "address_type IN ('HOME', 'WORK', 'OTHER')"));
        e.Property(x => x.CustomerId).HasColumnName("customer_id");
        e.Property(x => x.AddressType).HasColumnName("address_type");
        e.Property(x => x.Address).HasColumnName("address").HasColumnType("jsonb");
        e.Property(x => x.IsDefault).HasColumnName("is_default");
        e.HasOne<Domain.Customer>()
            .WithMany()
            .HasForeignKey(x => x.CustomerId)
            .OnDelete(DeleteBehavior.Restrict);
        e.HasIndex(x => x.TenantId);
        e.HasIndex(x => x.CustomerId);
    }

    private void ConfigureOutbox(EntityTypeBuilder<OutboxEvent> e)
    {
        e.ToTable("outbox_events", "customer", tb => tb.HasCheckConstraint("CK_OutboxEvents_Status", "status IN ('PENDING', 'PUBLISHED', 'FAILED')"));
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
        // Mirrors 11_customer.sql: the SQL has no inbox CHECK (only
        // "status text NOT NULL"), so the CHECK here follows the Shared Kernel
        // InboxEvent default and every other service: ('RECEIVED', 'PROCESSED',
        // 'FAILED'), default 'RECEIVED'.
        e.ToTable("inbox_events", "customer", tb => tb.HasCheckConstraint("CK_InboxEvents_Status", "status IN ('RECEIVED', 'PROCESSED', 'FAILED')"));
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
