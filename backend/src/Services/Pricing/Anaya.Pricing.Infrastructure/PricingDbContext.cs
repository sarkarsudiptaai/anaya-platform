using Anaya.Pricing.Application;
using Anaya.Pricing.Domain;
using Anaya.Shared.Kernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Anaya.Pricing.Infrastructure;

/// <summary>
/// Maps to the existing tables created by sql/03_pricing.sql. The schema is
/// managed by those SQL files (Babi runs them); this context NEVER calls
/// EnsureCreated or Migrate, and there are no EF migrations in this service.
/// Application code never uses this class directly — it goes through the
/// repository interfaces in Anaya.Pricing.Application.
/// </summary>
/// Unit of Work is this DbContext itself (Identity's shape): one SaveChanges
/// commits the entity change and the outbox row together.
/// </summary>
public sealed class PricingDbContext : DbContext, IPricingUnitOfWork
{
    private readonly ITenantProvider _tenantProvider;

    public PricingDbContext(DbContextOptions<PricingDbContext> options, ITenantProvider tenantProvider)
        : base(options)
    {
        _tenantProvider = tenantProvider;
    }

    public DbSet<PriceList> PriceLists => Set<PriceList>();
    public DbSet<PriceListItem> PriceListItems => Set<PriceListItem>();
    public DbSet<DiscountRule> DiscountRules => Set<DiscountRule>();
    public DbSet<Promotion> Promotions => Set<Promotion>();
    public DbSet<PromotionSku> PromotionSkus => Set<PromotionSku>();
    public DbSet<PriceChangeRequest> PriceChangeRequests => Set<PriceChangeRequest>();
    public DbSet<PriceHistory> PriceHistory => Set<PriceHistory>();
    public DbSet<PricingRule> PricingRules => Set<PricingRule>();
    public DbSet<OutboxEvent> OutboxEvents => Set<OutboxEvent>();
    public DbSet<InboxEvent> InboxEvents => Set<InboxEvent>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ConfigurePriceList(modelBuilder.Entity<PriceList>());
        ConfigurePriceListItem(modelBuilder.Entity<PriceListItem>());
        ConfigureDiscountRule(modelBuilder.Entity<DiscountRule>());
        ConfigurePromotion(modelBuilder.Entity<Promotion>());
        ConfigurePromotionSku(modelBuilder.Entity<PromotionSku>());
        ConfigurePriceChangeRequest(modelBuilder.Entity<PriceChangeRequest>());
        ConfigurePriceHistory(modelBuilder.Entity<PriceHistory>());
        ConfigurePricingRule(modelBuilder.Entity<PricingRule>());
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
            else if (entry.State == EntityState.Modified && entry.Entity is IAuditable modified)
            {
                modified.UpdatedAt = now;
                modified.Version++;
            }
        }

        return base.SaveChangesAsync(cancellationToken);
    }

    private void ConfigureAuditable<T>(EntityTypeBuilder<T> entity, string table)
        where T : class, IAuditable
        => ConfigureAuditable(entity, table, null);

    private void ConfigureAuditable<T>(EntityTypeBuilder<T> entity, string table, Action<TableBuilder>? tableConfig)
        where T : class, IAuditable
    {
        entity.ToTable(table, "pricing", tb => tableConfig?.Invoke(tb));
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

    private void ConfigurePriceList(EntityTypeBuilder<PriceList> e)
    {
        ConfigureAuditable(e, "price_lists", tb => tb.HasCheckConstraint("CK_PriceLists_Scope", "scope IN ('CENTRAL', 'STORE')"));
        e.Property(x => x.Code).HasColumnName("code");
        e.Property(x => x.Name).HasColumnName("name");
        e.Property(x => x.Scope).HasColumnName("scope");
        e.Property(x => x.StoreId).HasColumnName("store_id");
        e.Property(x => x.Currency).HasColumnName("currency");
        e.Property(x => x.Status).HasColumnName("status");
        e.Property(x => x.EffectiveFrom).HasColumnName("effective_from").HasColumnType("date");
        e.Property(x => x.EffectiveTo).HasColumnName("effective_to").HasColumnType("date");
        e.HasIndex(x => new { x.TenantId, x.Code }).IsUnique();
        e.HasIndex(x => x.StoreId);
    }

    private void ConfigurePriceListItem(EntityTypeBuilder<PriceListItem> e)
    {
        ConfigureAuditable(e, "price_list_items");
        e.Property(x => x.PriceListId).HasColumnName("price_list_id");
        e.Property(x => x.SkuId).HasColumnName("sku_id");
        e.Property(x => x.Mrp).HasColumnName("mrp").HasColumnType("numeric(18,2)");
        e.Property(x => x.SellingPrice).HasColumnName("selling_price").HasColumnType("numeric(18,2)");
        e.Property(x => x.ValidFrom).HasColumnName("valid_from").HasColumnType("date");
        e.Property(x => x.ValidTo).HasColumnName("valid_to").HasColumnType("date");
        e.HasOne<PriceList>()
            .WithMany()
            .HasForeignKey(x => x.PriceListId)
            .OnDelete(DeleteBehavior.Restrict);
        e.HasIndex(x => new { x.PriceListId, x.SkuId, x.ValidFrom }).IsUnique();
        e.HasIndex(x => x.SkuId);
    }

    private void ConfigureDiscountRule(EntityTypeBuilder<DiscountRule> e)
    {
        ConfigureAuditable(e, "discount_rules", tb => tb.HasCheckConstraint("CK_DiscountRules_Type", "discount_type IN ('PERCENT', 'FLAT')"));
        e.Property(x => x.Code).HasColumnName("code");
        e.Property(x => x.Name).HasColumnName("name");
        e.Property(x => x.DiscountType).HasColumnName("discount_type");
        e.Property(x => x.Value).HasColumnName("value").HasColumnType("numeric(18,2)");
        e.Property(x => x.MaxDiscountAmount).HasColumnName("max_discount_amount").HasColumnType("numeric(18,2)");
        e.Property(x => x.ValidFrom).HasColumnName("valid_from").HasColumnType("date");
        e.Property(x => x.ValidTo).HasColumnName("valid_to").HasColumnType("date");
        e.Property(x => x.Status).HasColumnName("status");
        e.HasIndex(x => new { x.TenantId, x.Code }).IsUnique();
    }

    private void ConfigurePromotion(EntityTypeBuilder<Promotion> e)
    {
        ConfigureAuditable(e, "promotions");
        e.Property(x => x.Code).HasColumnName("code");
        e.Property(x => x.Name).HasColumnName("name");
        e.Property(x => x.PromotionType).HasColumnName("promotion_type");
        e.Property(x => x.StartsAt).HasColumnName("starts_at");
        e.Property(x => x.EndsAt).HasColumnName("ends_at");
        e.Property(x => x.Status).HasColumnName("status");
        e.Property(x => x.PercentOff).HasColumnName("percent_off").HasColumnType("numeric(5,2)");
        e.Property(x => x.ThresholdAmount).HasColumnName("threshold_amount").HasColumnType("numeric(18,2)");
        e.Property(x => x.AmountOff).HasColumnName("amount_off").HasColumnType("numeric(18,2)");
        e.Property(x => x.BuyQty).HasColumnName("buy_qty").HasColumnType("numeric(18,4)");
        e.Property(x => x.GetQty).HasColumnName("get_qty").HasColumnType("numeric(18,4)");
        e.Property(x => x.RuleSkuId).HasColumnName("rule_sku_id");
        e.Property(x => x.Stackable).HasColumnName("stackable");
        e.HasIndex(x => new { x.TenantId, x.Code }).IsUnique();
    }

    private void ConfigurePricingRule(EntityTypeBuilder<PricingRule> e)
    {
        ConfigureAuditable(e, "pricing_rules");
        e.Property(x => x.Code).HasColumnName("code");
        e.Property(x => x.Name).HasColumnName("name");
        e.Property(x => x.RuleType).HasColumnName("rule_type");
        e.Property(x => x.Priority).HasColumnName("priority");
        e.Property(x => x.Stackable).HasColumnName("stackable");
        e.Property(x => x.ExclusivityGroup).HasColumnName("exclusivity_group");
        e.Property(x => x.SkuId).HasColumnName("sku_id");
        e.Property(x => x.CategoryId).HasColumnName("category_id");
        e.Property(x => x.MinQty).HasColumnName("min_qty").HasColumnType("numeric(18,4)");
        e.Property(x => x.ThresholdAmount).HasColumnName("threshold_amount").HasColumnType("numeric(18,2)");
        e.Property(x => x.Value).HasColumnName("value").HasColumnType("numeric(18,2)");
        e.Property(x => x.MaxDiscountAmount).HasColumnName("max_discount_amount").HasColumnType("numeric(18,2)");
        e.Property(x => x.BuyQty).HasColumnName("buy_qty").HasColumnType("numeric(18,4)");
        e.Property(x => x.GetQty).HasColumnName("get_qty").HasColumnType("numeric(18,4)");
        e.Property(x => x.BundleSkuIdsJson).HasColumnName("bundle_sku_ids_json").HasColumnType("jsonb");
        e.Property(x => x.CouponCode).HasColumnName("coupon_code");
        e.Property(x => x.ValidFrom).HasColumnName("valid_from");
        e.Property(x => x.ValidTo).HasColumnName("valid_to");
        e.Property(x => x.Status).HasColumnName("status");
        e.Ignore(x => x.BundleSkuIds);
        e.HasIndex(x => new { x.TenantId, x.Code }).IsUnique();
    }

    private void ConfigurePromotionSku(EntityTypeBuilder<PromotionSku> e)
    {
        // Junction table: id + FKs + tenant_id + created_at only, no updated_at / version.
        e.ToTable("promotion_skus", "pricing", tb => tb.HasCheckConstraint("CK_PromotionSkus_Type", "discount_type IN ('PERCENT', 'FLAT')"));
        e.HasKey(x => x.Id);
        e.Property(x => x.Id).HasColumnName("id").HasDefaultValueSql("gen_random_uuid()");
        e.Property(x => x.TenantId).HasColumnName("tenant_id");
        e.Property(x => x.PromotionId).HasColumnName("promotion_id");
        e.Property(x => x.SkuId).HasColumnName("sku_id");
        e.Property(x => x.DiscountType).HasColumnName("discount_type");
        e.Property(x => x.Value).HasColumnName("value").HasColumnType("numeric(18,2)");
        e.Property(x => x.CreatedAt).HasColumnName("created_at");
        e.HasOne<Promotion>()
            .WithMany()
            .HasForeignKey(x => x.PromotionId)
            .OnDelete(DeleteBehavior.Restrict);
        e.HasQueryFilter(x => x.TenantId == _tenantProvider.TenantId);
        e.HasIndex(x => x.PromotionId);
        e.HasIndex(x => x.SkuId);
    }

    private void ConfigurePriceChangeRequest(EntityTypeBuilder<PriceChangeRequest> e)
    {
        ConfigureAuditable(e, "price_change_requests", tb => tb.HasCheckConstraint("CK_PriceChangeRequests_Status", "status IN ('DRAFT', 'PENDING_APPROVAL', 'APPROVED', 'REJECTED', 'APPLIED')"));
        e.Property(x => x.SkuId).HasColumnName("sku_id");
        e.Property(x => x.OldPrice).HasColumnName("old_price").HasColumnType("numeric(18,2)");
        e.Property(x => x.NewPrice).HasColumnName("new_price").HasColumnType("numeric(18,2)");
        e.Property(x => x.Reason).HasColumnName("reason");
        e.Property(x => x.RequestedBy).HasColumnName("requested_by");
        e.Property(x => x.Status).HasColumnName("status");
        e.Property(x => x.ApprovedBy).HasColumnName("approved_by");
        e.Property(x => x.MarginCheckPassed).HasColumnName("margin_check_passed");
        e.HasIndex(x => x.SkuId);
        e.HasIndex(x => x.Status);
    }

    private void ConfigurePriceHistory(EntityTypeBuilder<PriceHistory> e)
    {
        // Append-only: created_at only, no updated_at / version.
        e.ToTable("price_history", "pricing");
        e.HasKey(x => x.Id);
        e.Property(x => x.Id).HasColumnName("id").HasDefaultValueSql("gen_random_uuid()");
        e.Property(x => x.TenantId).HasColumnName("tenant_id");
        e.Property(x => x.SkuId).HasColumnName("sku_id");
        e.Property(x => x.PriceListId).HasColumnName("price_list_id");
        e.Property(x => x.OldPrice).HasColumnName("old_price").HasColumnType("numeric(18,2)");
        e.Property(x => x.NewPrice).HasColumnName("new_price").HasColumnType("numeric(18,2)");
        e.Property(x => x.ChangedBy).HasColumnName("changed_by");
        e.Property(x => x.Reason).HasColumnName("reason");
        e.Property(x => x.CreatedAt).HasColumnName("created_at");
        e.HasOne<PriceList>()
            .WithMany()
            .HasForeignKey(x => x.PriceListId)
            .OnDelete(DeleteBehavior.Restrict);
        e.HasQueryFilter(x => x.TenantId == _tenantProvider.TenantId);
        e.HasIndex(x => x.SkuId);
        e.HasIndex(x => x.PriceListId);
    }

    private void ConfigureOutbox(EntityTypeBuilder<OutboxEvent> e)
    {
        e.ToTable("outbox_events", "pricing", tb => tb.HasCheckConstraint("CK_OutboxEvents_Status", "status IN ('PENDING', 'PUBLISHED', 'FAILED')"));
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
        e.ToTable("inbox_events", "pricing", tb => tb.HasCheckConstraint("CK_InboxEvents_Status", "status IN ('RECEIVED', 'PROCESSED', 'FAILED')"));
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
