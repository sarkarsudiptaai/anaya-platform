using Anaya.Catalog.Application;
using Anaya.Catalog.Application.Repositories;
using Anaya.Catalog.Domain;
using Anaya.Shared.Kernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Anaya.Catalog.Infrastructure;

/// <summary>
/// Maps to the existing tables created by sql/02_catalog.sql. The schema is managed
/// by those SQL files (Babi runs them); this context NEVER calls EnsureCreated or
/// Migrate, and there are no EF migrations in this service.
/// </summary>
public sealed class CatalogDbContext : DbContext, ICatalogDbContext, IUnitOfWork
{
    private readonly ITenantProvider _tenantProvider;

    public CatalogDbContext(DbContextOptions<CatalogDbContext> options, ITenantProvider tenantProvider)
        : base(options)
    {
        _tenantProvider = tenantProvider;
    }

    public DbSet<Category> Categories => Set<Category>();
    public DbSet<Brand> Brands => Set<Brand>();
    public DbSet<Uom> Uoms => Set<Uom>();
    public DbSet<Sku> Skus => Set<Sku>();
    public DbSet<SkuBarcode> SkuBarcodes => Set<SkuBarcode>();
    public DbSet<SkuUomConversion> SkuUomConversions => Set<SkuUomConversion>();
    public DbSet<VariantGroup> VariantGroups => Set<VariantGroup>();
    public DbSet<SkuVariant> SkuVariants => Set<SkuVariant>();
    public DbSet<TaxSlab> TaxSlabs => Set<TaxSlab>();
    public DbSet<HsnMaster> HsnMasters => Set<HsnMaster>();
    public DbSet<AttributeDefinition> AttributeDefinitions => Set<AttributeDefinition>();
    public DbSet<AttributeValue> AttributeValues => Set<AttributeValue>();
    public DbSet<HsnTenantRate> HsnTenantRates => Set<HsnTenantRate>();
    public DbSet<SkuUomPolicy> SkuUomPolicies => Set<SkuUomPolicy>();
    public DbSet<SkuMedia> SkuMedias => Set<SkuMedia>();
    public DbSet<KitComponent> KitComponents => Set<KitComponent>();
    public DbSet<SkuSubstitute> SkuSubstitutes => Set<SkuSubstitute>();
    public DbSet<OutboxEvent> OutboxEvents => Set<OutboxEvent>();
    public DbSet<InboxEvent> InboxEvents => Set<InboxEvent>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ConfigureCategory(modelBuilder.Entity<Category>());
        ConfigureBrand(modelBuilder.Entity<Brand>());
        ConfigureUom(modelBuilder.Entity<Uom>());
        ConfigureSku(modelBuilder.Entity<Sku>());
        ConfigureSkuBarcode(modelBuilder.Entity<SkuBarcode>());
        ConfigureSkuUomConversion(modelBuilder.Entity<SkuUomConversion>());
        ConfigureVariantGroup(modelBuilder.Entity<VariantGroup>());
        ConfigureSkuVariant(modelBuilder.Entity<SkuVariant>());
        ConfigureTaxSlab(modelBuilder.Entity<TaxSlab>());
        ConfigureHsnMaster(modelBuilder.Entity<HsnMaster>());
        ConfigurePlatformCatalog(modelBuilder);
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

    // Every entity is tenant-scoped: the query filter applies automatically, including
    // outbox/inbox. The relay worker bypasses it with IgnoreQueryFilters so it can
    // publish events for all tenants.
    private void ConfigureAuditable<T>(EntityTypeBuilder<T> entity, string table)
        where T : class, IAuditable
        => ConfigureAuditable(entity, table, null);

    private void ConfigureAuditable<T>(EntityTypeBuilder<T> entity, string table, Action<TableBuilder>? tableConfig)
        where T : class, IAuditable
    {
        entity.ToTable(table, "catalog", tb => tableConfig?.Invoke(tb));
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

    private void ConfigureCategory(EntityTypeBuilder<Category> e)
    {
        ConfigureAuditable(e, "categories");
        e.Property(x => x.Code).HasColumnName("code");
        e.Property(x => x.Name).HasColumnName("name");
        e.Property(x => x.ParentId).HasColumnName("parent_id");
        e.HasOne<Category>()
            .WithMany()
            .HasForeignKey(x => x.ParentId)
            .OnDelete(DeleteBehavior.Restrict);
        e.HasIndex(x => new { x.TenantId, x.Code }).IsUnique();
        e.HasIndex(x => x.ParentId);
    }

    private void ConfigureBrand(EntityTypeBuilder<Brand> e)
    {
        ConfigureAuditable(e, "brands");
        e.Property(x => x.Name).HasColumnName("name");
        e.HasIndex(x => new { x.TenantId, x.Name }).IsUnique();
    }

    private void ConfigureUom(EntityTypeBuilder<Uom> e)
    {
        ConfigureAuditable(e, "uoms");
        e.Property(x => x.Code).HasColumnName("code");
        e.Property(x => x.Name).HasColumnName("name");
        e.Property(x => x.IsBase).HasColumnName("is_base");
        e.Property(x => x.BaseUomId).HasColumnName("base_uom_id");
        e.Property(x => x.ConversionFactor).HasColumnName("conversion_factor").HasColumnType("numeric(18,4)");
        e.HasOne<Uom>()
            .WithMany()
            .HasForeignKey(x => x.BaseUomId)
            .OnDelete(DeleteBehavior.Restrict);
        e.HasIndex(x => new { x.TenantId, x.Code }).IsUnique();
        e.HasIndex(x => x.BaseUomId);
    }

    private void ConfigureSku(EntityTypeBuilder<Sku> e)
    {
        ConfigureAuditable(e, "skus", tb => tb.HasCheckConstraint("CK_Skus_MakeOrBuy", "make_or_buy IN ('MAKE', 'BUY')"));
        e.Property(x => x.SkuCode).HasColumnName("sku_code");
        e.Property(x => x.Name).HasColumnName("name");
        e.Property(x => x.CategoryId).HasColumnName("category_id");
        e.Property(x => x.BrandId).HasColumnName("brand_id");
        e.Property(x => x.BaseUomId).HasColumnName("base_uom_id");
        e.Property(x => x.MakeOrBuy).HasColumnName("make_or_buy");
        e.Property(x => x.HsnCode).HasColumnName("hsn_code");
        e.Property(x => x.Barcode).HasColumnName("barcode");
        e.Property(x => x.PluCode).HasColumnName("plu_code");
        e.HasIndex(x => new { x.TenantId, x.Barcode }).IsUnique()
            .HasFilter("barcode IS NOT NULL").HasDatabaseName("uq_skus_tenant_barcode");
        e.HasIndex(x => new { x.TenantId, x.PluCode }).IsUnique()
            .HasFilter("plu_code IS NOT NULL").HasDatabaseName("uq_skus_tenant_plu");
        e.Property(x => x.IsActive).HasColumnName("is_active");
        e.Property(x => x.LifecycleStatus).HasColumnName("lifecycle_status");
        e.Ignore(x => x.IsSellable);
        e.Ignore(x => x.IsReturnable);
        e.HasOne<Category>()
            .WithMany()
            .HasForeignKey(x => x.CategoryId)
            .OnDelete(DeleteBehavior.Restrict);
        e.HasOne<Brand>()
            .WithMany()
            .HasForeignKey(x => x.BrandId)
            .OnDelete(DeleteBehavior.Restrict);
        e.HasOne<Uom>()
            .WithMany()
            .HasForeignKey(x => x.BaseUomId)
            .OnDelete(DeleteBehavior.Restrict);
        e.HasIndex(x => new { x.TenantId, x.SkuCode }).IsUnique();
        e.HasIndex(x => x.CategoryId);
        e.HasIndex(x => x.BrandId);
        e.HasIndex(x => x.BaseUomId);
    }

    // Slice 7 (S-E6.2): barcode register — tenant-unique active barcode.
    private void ConfigureSkuBarcode(EntityTypeBuilder<SkuBarcode> e)
    {
        ConfigureAuditable(e, "sku_barcodes", tb =>
        {
            tb.HasCheckConstraint("CK_SkuBarcodes_Kind",
                "kind IN ('PRIMARY', 'PACK', 'ALIAS')");
            tb.HasCheckConstraint("CK_SkuBarcodes_Multiplier",
                "qty_multiplier > 0");
        });
        e.Property(x => x.SkuId).HasColumnName("sku_id");
        e.Property(x => x.Barcode).HasColumnName("barcode");
        e.Property(x => x.Kind).HasColumnName("kind");
        e.Property(x => x.QtyMultiplier).HasColumnName("qty_multiplier")
            .HasColumnType("numeric(18,4)");
        e.Property(x => x.UomCode).HasColumnName("uom_code");
        e.Property(x => x.IsActive).HasColumnName("is_active");
        e.HasIndex(x => new { x.TenantId, x.Barcode }).IsUnique()
            .HasFilter("is_active")
            .HasDatabaseName("uq_sku_barcodes_tenant_barcode_active");
        e.HasIndex(x => x.SkuId);
        e.HasOne<Sku>().WithMany().HasForeignKey(x => x.SkuId)
            .OnDelete(DeleteBehavior.Restrict);
    }

    private void ConfigureSkuUomConversion(EntityTypeBuilder<SkuUomConversion> e)
    {
        // Composite PK per DDL; Id is a plain column, and there is no updated_at / version.
        e.ToTable("sku_uom_conversions", "catalog");
        e.HasKey(x => new { x.SkuId, x.FromUomId, x.ToUomId });
        e.Property(x => x.Id).HasColumnName("id").HasDefaultValueSql("gen_random_uuid()");
        e.Property(x => x.TenantId).HasColumnName("tenant_id");
        e.Property(x => x.SkuId).HasColumnName("sku_id");
        e.Property(x => x.FromUomId).HasColumnName("from_uom_id");
        e.Property(x => x.ToUomId).HasColumnName("to_uom_id");
        e.Property(x => x.Factor).HasColumnName("factor").HasColumnType("numeric(18,4)");
        e.Property(x => x.CreatedAt).HasColumnName("created_at");
        e.HasOne<Sku>()
            .WithMany()
            .HasForeignKey(x => x.SkuId)
            .OnDelete(DeleteBehavior.Restrict);
        e.HasOne<Uom>()
            .WithMany()
            .HasForeignKey(x => x.FromUomId)
            .OnDelete(DeleteBehavior.Restrict);
        e.HasOne<Uom>()
            .WithMany()
            .HasForeignKey(x => x.ToUomId)
            .OnDelete(DeleteBehavior.Restrict);
        e.HasQueryFilter(x => x.TenantId == _tenantProvider.TenantId);
        e.HasIndex(x => x.SkuId);
    }

    private void ConfigureVariantGroup(EntityTypeBuilder<VariantGroup> e)
    {
        ConfigureAuditable(e, "variant_groups");
        e.Property(x => x.Name).HasColumnName("name");
        e.Property(x => x.Description).HasColumnName("description");
    }

    private void ConfigureSkuVariant(EntityTypeBuilder<SkuVariant> e)
    {
        ConfigureAuditable(e, "sku_variants");
        e.Property(x => x.VariantGroupId).HasColumnName("variant_group_id");
        e.Property(x => x.SkuId).HasColumnName("sku_id");
        e.Property(x => x.AttributeName).HasColumnName("attribute_name");
        e.Property(x => x.AttributeValue).HasColumnName("attribute_value");
        e.HasOne<VariantGroup>()
            .WithMany()
            .HasForeignKey(x => x.VariantGroupId)
            .OnDelete(DeleteBehavior.Restrict);
        e.HasOne<Sku>()
            .WithMany()
            .HasForeignKey(x => x.SkuId)
            .OnDelete(DeleteBehavior.Restrict);
        e.HasIndex(x => new { x.VariantGroupId, x.SkuId, x.AttributeName }).IsUnique();
        e.HasIndex(x => x.VariantGroupId);
        e.HasIndex(x => x.SkuId);
    }

    private void ConfigureTaxSlab(EntityTypeBuilder<TaxSlab> e)
    {
        ConfigureAuditable(e, "tax_slabs");
        e.Property(x => x.Code).HasColumnName("code");
        e.Property(x => x.CgstRate).HasColumnName("cgst_rate").HasColumnType("numeric(5,2)");
        e.Property(x => x.SgstRate).HasColumnName("sgst_rate").HasColumnType("numeric(5,2)");
        e.Property(x => x.IgstRate).HasColumnName("igst_rate").HasColumnType("numeric(5,2)");
        e.Property(x => x.EffectiveFrom).HasColumnName("effective_from").HasColumnType("date");
        e.Property(x => x.EffectiveTo).HasColumnName("effective_to").HasColumnType("date");
        e.HasIndex(x => new { x.TenantId, x.Code, x.EffectiveFrom }).IsUnique();
    }

    private void ConfigureHsnMaster(EntityTypeBuilder<HsnMaster> e)
    {
        ConfigureAuditable(e, "hsn_masters");
        e.Property(x => x.HsnCode).HasColumnName("hsn_code");
        e.Property(x => x.Description).HasColumnName("description");
        e.Property(x => x.GstRate).HasColumnName("gst_rate").HasColumnType("numeric(5,2)");
        // DDL: hsn_code is UNIQUE across all tenants, not per tenant.
        e.HasIndex(x => x.HsnCode).IsUnique();
    }


    // Slice 11 catalog platform tables (sql/02_catalog.sql Slice 11 block).
    private void ConfigurePlatformCatalog(ModelBuilder modelBuilder)
    {
        var def = modelBuilder.Entity<AttributeDefinition>();
        ConfigureAuditable(def, "attribute_definitions");
        def.Property(x => x.EntityType).HasColumnName("entity_type");
        def.Property(x => x.Code).HasColumnName("code");
        def.Property(x => x.Label).HasColumnName("label");
        def.Property(x => x.DataType).HasColumnName("data_type");
        def.Property(x => x.IsRequired).HasColumnName("is_required");
        def.Property(x => x.IsSearchable).HasColumnName("is_searchable");
        def.Property(x => x.EnumValuesJson).HasColumnName("enum_values_json").HasColumnType("jsonb");
        def.Property(x => x.SortOrder).HasColumnName("sort_order");
        def.Property(x => x.IsActive).HasColumnName("is_active");
        def.HasIndex(x => new { x.TenantId, x.EntityType, x.Code }).IsUnique();

        var val = modelBuilder.Entity<AttributeValue>();
        ConfigureAuditable(val, "attribute_values");
        val.Property(x => x.DefinitionId).HasColumnName("definition_id");
        val.Property(x => x.EntityType).HasColumnName("entity_type");
        val.Property(x => x.EntityId).HasColumnName("entity_id");
        val.Property(x => x.ValueText).HasColumnName("value_text");
        val.Property(x => x.ValueNumber).HasColumnName("value_number").HasColumnType("numeric(18,4)");
        val.Property(x => x.ValueBool).HasColumnName("value_bool");
        val.Property(x => x.ValueDate).HasColumnName("value_date").HasColumnType("date");
        val.Ignore(x => x.DisplayValue);
        val.HasIndex(x => new { x.TenantId, x.DefinitionId, x.EntityId }).IsUnique();
        val.HasIndex(x => new { x.TenantId, x.EntityType, x.ValueText });

        var rate = modelBuilder.Entity<HsnTenantRate>();
        ConfigureAuditable(rate, "hsn_tenant_rates");
        rate.Property(x => x.HsnCode).HasColumnName("hsn_code");
        rate.Property(x => x.GstRate).HasColumnName("gst_rate").HasColumnType("numeric(5,2)");
        rate.Property(x => x.CessRate).HasColumnName("cess_rate").HasColumnType("numeric(5,2)");
        rate.Property(x => x.EffectiveFrom).HasColumnName("effective_from").HasColumnType("date");
        rate.Property(x => x.EffectiveTo).HasColumnName("effective_to").HasColumnType("date");
        rate.Property(x => x.Reason).HasColumnName("reason");
        rate.HasIndex(x => new { x.TenantId, x.HsnCode, x.EffectiveFrom }).IsUnique();

        var pol = modelBuilder.Entity<SkuUomPolicy>();
        ConfigureAuditable(pol, "sku_uom_policies");
        pol.Property(x => x.SkuId).HasColumnName("sku_id");
        pol.Property(x => x.StockUomId).HasColumnName("stock_uom_id");
        pol.Property(x => x.PurchaseUomId).HasColumnName("purchase_uom_id");
        pol.Property(x => x.SaleUomId).HasColumnName("sale_uom_id");
        pol.Property(x => x.AllowFractional).HasColumnName("allow_fractional");
        pol.Property(x => x.MinSaleQty).HasColumnName("min_sale_qty").HasColumnType("numeric(18,4)");
        pol.HasIndex(x => new { x.TenantId, x.SkuId }).IsUnique();

        var media = modelBuilder.Entity<SkuMedia>();
        ConfigureAuditable(media, "sku_media");
        media.Property(x => x.SkuId).HasColumnName("sku_id");
        media.Property(x => x.Url).HasColumnName("url");
        media.Property(x => x.MediaType).HasColumnName("media_type");
        media.Property(x => x.SortOrder).HasColumnName("sort_order");
        media.Property(x => x.IsPrimary).HasColumnName("is_primary");
        media.HasIndex(x => new { x.TenantId, x.SkuId });

        var kit = modelBuilder.Entity<KitComponent>();
        ConfigureAuditable(kit, "kit_components");
        kit.Property(x => x.KitSkuId).HasColumnName("kit_sku_id");
        kit.Property(x => x.ComponentSkuId).HasColumnName("component_sku_id");
        kit.Property(x => x.Qty).HasColumnName("qty").HasColumnType("numeric(18,4)");
        kit.HasIndex(x => new { x.TenantId, x.KitSkuId, x.ComponentSkuId }).IsUnique();

        var sub = modelBuilder.Entity<SkuSubstitute>();
        ConfigureAuditable(sub, "sku_substitutes");
        sub.Property(x => x.SkuId).HasColumnName("sku_id");
        sub.Property(x => x.SubstituteSkuId).HasColumnName("substitute_sku_id");
        sub.Property(x => x.Priority).HasColumnName("priority");
        sub.Property(x => x.Reason).HasColumnName("reason");
        sub.HasIndex(x => new { x.TenantId, x.SkuId, x.SubstituteSkuId }).IsUnique();
    }

    private void ConfigureOutbox(EntityTypeBuilder<OutboxEvent> e)
    {
        e.ToTable("outbox_events", "catalog", tb => tb.HasCheckConstraint("CK_OutboxEvents_Status", "status IN ('PENDING', 'PUBLISHED', 'FAILED')"));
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
        e.ToTable("inbox_events", "catalog", tb => tb.HasCheckConstraint("CK_InboxEvents_Status", "status IN ('RECEIVED', 'PROCESSED', 'FAILED')"));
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
