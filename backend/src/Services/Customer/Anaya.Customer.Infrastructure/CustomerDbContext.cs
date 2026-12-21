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
/// <c>Domain.Customer</c> everywhere in this project. Slice 10 Part A: D-3 is
/// FROZEN by Babi (2026-12-20) — phone-first identity; the normalised mobile
/// is unique per tenant among live customers (partial unique index).
/// LoyaltyAccount/CustomerCreditAccount/Coupon Version is a concurrency
/// token (double-spend / single-use guard).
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
    public DbSet<LoyaltyPointsLot> LoyaltyPointsLots => Set<LoyaltyPointsLot>();
    public DbSet<CustomerSegment> CustomerSegments => Set<CustomerSegment>();
    public DbSet<Campaign> Campaigns => Set<Campaign>();
    public DbSet<Coupon> Coupons => Set<Coupon>();
    public DbSet<CustomerCreditAccount> CustomerCreditAccounts => Set<CustomerCreditAccount>();
    public DbSet<CustomerCreditTransaction> CustomerCreditTransactions => Set<CustomerCreditTransaction>();
    public DbSet<CustomerAuditLog> CustomerAuditLogs => Set<CustomerAuditLog>();
    public DbSet<StorefrontOtpChallenge> StorefrontOtpChallenges => Set<StorefrontOtpChallenge>();
    public DbSet<StorefrontRefreshSession> StorefrontRefreshSessions => Set<StorefrontRefreshSession>();
    public DbSet<OutboxEvent> OutboxEvents => Set<OutboxEvent>();
    public DbSet<InboxEvent> InboxEvents => Set<InboxEvent>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ConfigureCustomer(modelBuilder.Entity<Domain.Customer>());
        ConfigureLoyaltyAccount(modelBuilder.Entity<LoyaltyAccount>());
        ConfigureLoyaltyTransaction(modelBuilder.Entity<LoyaltyTransaction>());
        ConfigureLoyaltyTier(modelBuilder.Entity<LoyaltyTier>());
        ConfigureCustomerAddress(modelBuilder.Entity<CustomerAddress>());
        ConfigureLoyaltyPointsLot(modelBuilder.Entity<LoyaltyPointsLot>());
        ConfigureCustomerSegment(modelBuilder.Entity<CustomerSegment>());
        ConfigureCampaign(modelBuilder.Entity<Campaign>());
        ConfigureCoupon(modelBuilder.Entity<Coupon>());
        ConfigureCustomerCreditAccount(modelBuilder.Entity<CustomerCreditAccount>());
        ConfigureCustomerCreditTransaction(modelBuilder.Entity<CustomerCreditTransaction>());
        ConfigureCustomerAuditLog(modelBuilder.Entity<CustomerAuditLog>());
        ConfigureStorefrontOtpChallenge(modelBuilder.Entity<StorefrontOtpChallenge>());
        ConfigureStorefrontRefreshSession(modelBuilder.Entity<StorefrontRefreshSession>());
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
            tb.HasCheckConstraint("CK_Customers_Status",
                "status IN ('ACTIVE', 'INACTIVE', 'MERGED', 'ERASED')"));
        e.Property(x => x.Code).HasColumnName("code");
        e.Property(x => x.FullName).HasColumnName("full_name");
        e.Property(x => x.Phone).HasColumnName("phone");
        e.Property(x => x.Email).HasColumnName("email");
        e.Property(x => x.IdentityKeyType).HasColumnName("identity_key_type");
        e.Property(x => x.Status).HasColumnName("status");
        e.Property(x => x.MarketingConsent).HasColumnName("marketing_consent");
        e.Property(x => x.ConsentUpdatedAt).HasColumnName("consent_updated_at");
        e.Property(x => x.ConsentSource).HasColumnName("consent_source");
        e.Property(x => x.PreferredChannel).HasColumnName("preferred_channel");
        e.Property(x => x.PreferredLanguage).HasColumnName("preferred_language");
        e.Property(x => x.MergedIntoCustomerId).HasColumnName("merged_into_customer_id");
        e.Property(x => x.ErasedAt).HasColumnName("erased_at");
        e.Property(x => x.LastPurchaseAt).HasColumnName("last_purchase_at");
        // DDL: code is UNIQUE per tenant (not globally).
        e.HasIndex(x => new { x.TenantId, x.Code }).IsUnique();
        // D-3: normalised phone unique per tenant among live customers;
        // MERGED/ERASED rows leave the index (history kept, number freed).
        e.HasIndex(x => new { x.TenantId, x.Phone }).IsUnique()
            .HasFilter("phone IS NOT NULL AND status IN ('ACTIVE', 'INACTIVE')");
        e.HasIndex(x => x.TenantId);
        e.HasIndex(x => x.Email);
        e.HasIndex(x => x.Status);
    }

    private void ConfigureLoyaltyAccount(EntityTypeBuilder<LoyaltyAccount> e)
    {
        ConfigureAuditable(e, "loyalty_accounts");
        e.Property(x => x.CustomerId).HasColumnName("customer_id");
        e.Property(x => x.PointsBalance).HasColumnName("points_balance");
        e.Property(x => x.PointsDebt).HasColumnName("points_debt");
        e.Property(x => x.LifetimeEarned).HasColumnName("lifetime_earned");
        e.Property(x => x.Tier).HasColumnName("tier");
        // Double-spend guard: concurrent postings conflict, never both win.
        e.Property(x => x.Version).IsConcurrencyToken();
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
            tb.HasCheckConstraint("CK_LoyaltyTransactions_TxnType",
                "txn_type IN ('EARN', 'REDEEM', 'ADJUST', 'EXPIRE', 'CLAWBACK', 'REDEEM_REVERSAL', 'MERGE_IN', 'MERGE_OUT')"));
        e.Property(x => x.LoyaltyAccountId).HasColumnName("loyalty_account_id");
        e.Property(x => x.SaleId).HasColumnName("sale_id");
        e.Property(x => x.PointsDelta).HasColumnName("points_delta");
        e.Property(x => x.TxnType).HasColumnName("txn_type");
        e.Property(x => x.BalanceAfter).HasColumnName("balance_after");
        e.Property(x => x.IdempotencyKey).HasColumnName("idempotency_key");
        e.Property(x => x.Reason).HasColumnName("reason");
        e.Property(x => x.ReferenceType).HasColumnName("reference_type");
        e.Property(x => x.ReferenceId).HasColumnName("reference_id");
        e.Property(x => x.EarnBaseAmount).HasColumnName("earn_base_amount")
            .HasColumnType("numeric(18,2)");
        e.HasIndex(x => new { x.TenantId, x.IdempotencyKey }).IsUnique()
            .HasFilter("idempotency_key IS NOT NULL");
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


    private void ConfigureLoyaltyPointsLot(EntityTypeBuilder<LoyaltyPointsLot> e)
    {
        ConfigureAuditable(e, "loyalty_points_lots");
        e.Property(x => x.LoyaltyAccountId).HasColumnName("loyalty_account_id");
        e.Property(x => x.SourceTransactionId).HasColumnName("source_transaction_id");
        e.Property(x => x.OriginalPoints).HasColumnName("original_points");
        e.Property(x => x.RemainingPoints).HasColumnName("remaining_points");
        e.Property(x => x.ExpiresAt).HasColumnName("expires_at");
        e.HasOne<LoyaltyAccount>().WithMany()
            .HasForeignKey(x => x.LoyaltyAccountId).OnDelete(DeleteBehavior.Restrict);
        e.HasIndex(x => new { x.LoyaltyAccountId, x.ExpiresAt });
        e.HasIndex(x => x.TenantId);
    }

    private void ConfigureCustomerSegment(EntityTypeBuilder<CustomerSegment> e)
    {
        ConfigureAuditable(e, "customer_segments");
        e.Property(x => x.Name).HasColumnName("name");
        e.Property(x => x.Tier).HasColumnName("tier");
        e.Property(x => x.MinPoints).HasColumnName("min_points");
        e.Property(x => x.MaxPoints).HasColumnName("max_points");
        e.Property(x => x.LastPurchaseWithinDays).HasColumnName("last_purchase_within_days");
        e.Property(x => x.NoPurchaseForDays).HasColumnName("no_purchase_for_days");
        e.Property(x => x.RequireMarketingConsent).HasColumnName("require_marketing_consent");
        e.Property(x => x.IsActive).HasColumnName("is_active");
        e.HasIndex(x => x.TenantId);
    }

    private void ConfigureCampaign(EntityTypeBuilder<Campaign> e)
    {
        ConfigureAuditable(e, "campaigns", tb =>
            tb.HasCheckConstraint("CK_Campaigns_Status", "status IN ('DRAFT', 'ACTIVE', 'ENDED')"));
        e.Property(x => x.Name).HasColumnName("name");
        e.Property(x => x.SegmentId).HasColumnName("segment_id");
        e.Property(x => x.Status).HasColumnName("status");
        e.Property(x => x.CouponValueType).HasColumnName("coupon_value_type");
        e.Property(x => x.CouponValue).HasColumnName("coupon_value").HasColumnType("numeric(18,2)");
        e.Property(x => x.MinBillAmount).HasColumnName("min_bill_amount").HasColumnType("numeric(18,2)");
        e.Property(x => x.MaxDiscount).HasColumnName("max_discount").HasColumnType("numeric(18,2)");
        e.Property(x => x.CouponValidityDays).HasColumnName("coupon_validity_days");
        e.Property(x => x.CodePrefix).HasColumnName("code_prefix");
        e.Property(x => x.NotificationIntent).HasColumnName("notification_intent");
        e.HasOne<CustomerSegment>().WithMany()
            .HasForeignKey(x => x.SegmentId).OnDelete(DeleteBehavior.Restrict);
        e.HasIndex(x => x.TenantId);
    }

    private void ConfigureCoupon(EntityTypeBuilder<Coupon> e)
    {
        ConfigureAuditable(e, "coupons", tb =>
            tb.HasCheckConstraint("CK_Coupons_Status", "status IN ('ISSUED', 'REDEEMED', 'EXPIRED', 'VOID')"));
        e.Property(x => x.CampaignId).HasColumnName("campaign_id");
        e.Property(x => x.CustomerId).HasColumnName("customer_id");
        e.Property(x => x.Code).HasColumnName("code");
        e.Property(x => x.ValueType).HasColumnName("value_type");
        e.Property(x => x.Value).HasColumnName("value").HasColumnType("numeric(18,2)");
        e.Property(x => x.MinBillAmount).HasColumnName("min_bill_amount").HasColumnType("numeric(18,2)");
        e.Property(x => x.MaxDiscount).HasColumnName("max_discount").HasColumnType("numeric(18,2)");
        e.Property(x => x.Status).HasColumnName("status");
        e.Property(x => x.ValidFrom).HasColumnName("valid_from");
        e.Property(x => x.ValidUntil).HasColumnName("valid_until");
        e.Property(x => x.RedeemedAt).HasColumnName("redeemed_at");
        e.Property(x => x.RedeemedSaleId).HasColumnName("redeemed_sale_id");
        e.Property(x => x.DiscountAmount).HasColumnName("discount_amount").HasColumnType("numeric(18,2)");
        e.Property(x => x.Version).IsConcurrencyToken();
        e.HasOne<Campaign>().WithMany()
            .HasForeignKey(x => x.CampaignId).OnDelete(DeleteBehavior.Restrict);
        e.HasOne<Domain.Customer>().WithMany()
            .HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
        e.HasIndex(x => new { x.TenantId, x.Code }).IsUnique();
        e.HasIndex(x => new { x.CampaignId, x.CustomerId }).IsUnique();
        e.HasIndex(x => x.CustomerId);
        e.HasIndex(x => x.RedeemedSaleId);
        e.HasIndex(x => x.TenantId);
    }

    private void ConfigureCustomerCreditAccount(EntityTypeBuilder<CustomerCreditAccount> e)
    {
        ConfigureAuditable(e, "customer_credit_accounts", tb =>
            tb.HasCheckConstraint("CK_CustomerCreditAccounts_Status", "status IN ('ACTIVE', 'BLOCKED')"));
        e.Property(x => x.CustomerId).HasColumnName("customer_id");
        e.Property(x => x.CreditLimit).HasColumnName("credit_limit").HasColumnType("numeric(18,2)");
        e.Property(x => x.BalanceDue).HasColumnName("balance_due").HasColumnType("numeric(18,2)");
        e.Property(x => x.Status).HasColumnName("status");
        e.Property(x => x.LastDebitAt).HasColumnName("last_debit_at");
        e.Property(x => x.LastPaymentAt).HasColumnName("last_payment_at");
        e.Property(x => x.Version).IsConcurrencyToken();
        e.Ignore(x => x.AvailableCredit);
        e.HasOne<Domain.Customer>().WithMany()
            .HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
        e.HasIndex(x => x.CustomerId).IsUnique();
        e.HasIndex(x => x.TenantId);
    }

    private void ConfigureCustomerCreditTransaction(
        EntityTypeBuilder<CustomerCreditTransaction> e)
    {
        // Append-only amounts; RemainingAmount is the FIFO allocation projection.
        ConfigureAppendOnly(e, "customer_credit_transactions", tb =>
            tb.HasCheckConstraint("CK_CustomerCreditTransactions_TxnType",
                "txn_type IN ('DEBIT', 'REPAYMENT', 'REVERSAL')"));
        e.Property(x => x.CreditAccountId).HasColumnName("credit_account_id");
        e.Property(x => x.CustomerId).HasColumnName("customer_id");
        e.Property(x => x.SaleId).HasColumnName("sale_id");
        e.Property(x => x.TxnType).HasColumnName("txn_type");
        e.Property(x => x.Amount).HasColumnName("amount").HasColumnType("numeric(18,2)");
        e.Property(x => x.RemainingAmount).HasColumnName("remaining_amount").HasColumnType("numeric(18,2)");
        e.Property(x => x.BalanceAfter).HasColumnName("balance_after").HasColumnType("numeric(18,2)");
        e.Property(x => x.DueDate).HasColumnName("due_date");
        e.Property(x => x.IdempotencyKey).HasColumnName("idempotency_key");
        e.Property(x => x.Reason).HasColumnName("reason");
        e.HasOne<CustomerCreditAccount>().WithMany()
            .HasForeignKey(x => x.CreditAccountId).OnDelete(DeleteBehavior.Restrict);
        e.HasIndex(x => new { x.TenantId, x.IdempotencyKey }).IsUnique()
            .HasFilter("idempotency_key IS NOT NULL");
        e.HasIndex(x => x.CreditAccountId);
        e.HasIndex(x => x.CustomerId);
        e.HasIndex(x => x.SaleId);
        e.HasIndex(x => x.TenantId);
    }

    private void ConfigureCustomerAuditLog(EntityTypeBuilder<CustomerAuditLog> e)
    {
        ConfigureAppendOnly(e, "customer_audit_log");
        e.Property(x => x.CustomerId).HasColumnName("customer_id");
        e.Property(x => x.Action).HasColumnName("action");
        e.Property(x => x.ActorId).HasColumnName("actor_id");
        e.Property(x => x.ApproverId).HasColumnName("approver_id");
        e.Property(x => x.Reason).HasColumnName("reason");
        e.Property(x => x.Detail).HasColumnName("detail");
        e.HasIndex(x => x.CustomerId);
        e.HasIndex(x => x.TenantId);
    }

    // C6/G3-G4 storefront auth (sql/11_customer.sql appended block).
    private void ConfigureStorefrontOtpChallenge(EntityTypeBuilder<StorefrontOtpChallenge> e)
    {
        ConfigureAuditable(e, "storefront_otp_challenges");
        e.Property(x => x.Phone).HasColumnName("phone");
        e.Property(x => x.CodeHash).HasColumnName("code_hash");
        e.Property(x => x.Salt).HasColumnName("salt");
        e.Property(x => x.Attempts).HasColumnName("attempts");
        e.Property(x => x.ExpiresAt).HasColumnName("expires_at");
        e.Property(x => x.ConsumedAt).HasColumnName("consumed_at");
        e.HasIndex(x => new { x.TenantId, x.Phone, x.CreatedAt });
    }

    private void ConfigureStorefrontRefreshSession(EntityTypeBuilder<StorefrontRefreshSession> e)
    {
        ConfigureAuditable(e, "storefront_refresh_sessions");
        e.Property(x => x.CustomerId).HasColumnName("customer_id");
        e.Property(x => x.FamilyId).HasColumnName("family_id");
        e.Property(x => x.TokenHash).HasColumnName("token_hash");
        e.Property(x => x.ExpiresAt).HasColumnName("expires_at");
        e.Property(x => x.RevokedAt).HasColumnName("revoked_at");
        e.Property(x => x.ReplacedBySessionId).HasColumnName("replaced_by_session_id");
        e.HasIndex(x => x.TokenHash).IsUnique();
        e.HasIndex(x => new { x.TenantId, x.CustomerId });
        e.HasIndex(x => x.FamilyId);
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
