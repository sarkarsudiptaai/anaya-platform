using Anaya.Procurement.Application;
using Anaya.Procurement.Application.Repositories;
using Anaya.Procurement.Domain;
using Anaya.Shared.Kernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Anaya.Procurement.Infrastructure;

/// <summary>
/// Maps to the existing tables created by sql/04_procurement.sql. The schema is managed
/// by those SQL files (Babi runs them); this context NEVER calls EnsureCreated or
/// Migrate, and there are no EF migrations in this service.
///
/// Cross-service references (identity.stores, catalog.skus, catalog.uoms,
/// inventory.batches) are plain uuid columns with no FK — only in-service FKs
/// are configured here.
/// </summary>
public sealed class ProcurementDbContext : DbContext, IProcurementDbContext, IUnitOfWork
{
    private readonly ITenantProvider _tenantProvider;

    public ProcurementDbContext(DbContextOptions<ProcurementDbContext> options, ITenantProvider tenantProvider)
        : base(options)
    {
        _tenantProvider = tenantProvider;
    }

    public DbSet<Supplier> Suppliers => Set<Supplier>();
    public DbSet<PurchaseOrder> PurchaseOrders => Set<PurchaseOrder>();
    public DbSet<PurchaseOrderLine> PurchaseOrderLines => Set<PurchaseOrderLine>();
    public DbSet<GoodsReceipt> GoodsReceipts => Set<GoodsReceipt>();
    public DbSet<GoodsReceiptLine> GoodsReceiptLines => Set<GoodsReceiptLine>();
    public DbSet<SupplierInvoice> SupplierInvoices => Set<SupplierInvoice>();
    public DbSet<ThreeWayMatch> ThreeWayMatches => Set<ThreeWayMatch>();
    public DbSet<SupplierReturn> SupplierReturns => Set<SupplierReturn>();
    public DbSet<SupplierPriceTerm> SupplierPriceTerms => Set<SupplierPriceTerm>();
    public DbSet<MatchToleranceConfig> MatchToleranceConfigs => Set<MatchToleranceConfig>();
    public DbSet<OutboxEvent> OutboxEvents => Set<OutboxEvent>();
    public DbSet<InboxEvent> InboxEvents => Set<InboxEvent>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ConfigureSupplier(modelBuilder.Entity<Supplier>());
        ConfigurePurchaseOrder(modelBuilder.Entity<PurchaseOrder>());
        ConfigurePurchaseOrderLine(modelBuilder.Entity<PurchaseOrderLine>());
        ConfigureGoodsReceipt(modelBuilder.Entity<GoodsReceipt>());
        ConfigureGoodsReceiptLine(modelBuilder.Entity<GoodsReceiptLine>());
        ConfigureSupplierInvoice(modelBuilder.Entity<SupplierInvoice>());
        ConfigureThreeWayMatch(modelBuilder.Entity<ThreeWayMatch>());
        ConfigureSupplierReturn(modelBuilder.Entity<SupplierReturn>());
        ConfigureSlice12(modelBuilder);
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
        entity.ToTable(table, "procurement", tb => tableConfig?.Invoke(tb));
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

    private void ConfigureSupplier(EntityTypeBuilder<Supplier> e)
    {
        ConfigureAuditable(e, "suppliers", tb => tb.HasCheckConstraint("CK_Suppliers_Status", "status IN ('ACTIVE', 'INACTIVE')"));
        e.Property(x => x.Code).HasColumnName("code");
        e.Property(x => x.Name).HasColumnName("name");
        e.Property(x => x.Gstin).HasColumnName("gstin");
        e.Property(x => x.ContactJson).HasColumnName("contact").HasColumnType("jsonb");
        e.Property(x => x.PaymentTerms).HasColumnName("payment_terms");
        e.Property(x => x.Status).HasColumnName("status");
        e.Property(x => x.LeadTimeDays).HasColumnName("lead_time_days");
        e.Property(x => x.Moq).HasColumnName("moq").HasColumnType("numeric(18,4)");
        e.Property(x => x.Rating).HasColumnName("rating").HasColumnType("numeric(3,2)");
        e.Property(x => x.PaymentTermsDays).HasColumnName("payment_terms_days");
        e.HasIndex(x => new { x.TenantId, x.Code }).IsUnique();
        e.HasIndex(x => x.TenantId);
    }

    private void ConfigurePurchaseOrder(EntityTypeBuilder<PurchaseOrder> e)
    {
        ConfigureAuditable(e, "purchase_orders", tb => tb.HasCheckConstraint("CK_PurchaseOrders_Status", "status IN ('DRAFT', 'SENT', 'PARTIALLY_RECEIVED', 'RECEIVED', 'CLOSED', 'CANCELLED')"));
        e.Property(x => x.PoNumber).HasColumnName("po_number");
        e.Property(x => x.SupplierId).HasColumnName("supplier_id");
        e.Property(x => x.StoreId).HasColumnName("store_id");
        e.Property(x => x.Status).HasColumnName("status");
        e.Property(x => x.OrderDate).HasColumnName("order_date").HasColumnType("date");
        e.Property(x => x.ExpectedDate).HasColumnName("expected_date").HasColumnType("date");
        e.Property(x => x.TotalAmount).HasColumnName("total_amount").HasColumnType("numeric(18,2)");
        e.Property(x => x.ApprovedBy).HasColumnName("approved_by");
        e.Property(x => x.IdempotencyKey).HasColumnName("idempotency_key");
        e.HasOne<Supplier>()
            .WithMany()
            .HasForeignKey(x => x.SupplierId)
            .OnDelete(DeleteBehavior.Restrict);
        e.HasIndex(x => x.PoNumber).IsUnique();
        e.HasIndex(x => x.IdempotencyKey).IsUnique();
        e.HasIndex(x => new { x.TenantId, x.Status });
        e.HasIndex(x => x.SupplierId);
        e.HasIndex(x => x.TenantId);
    }

    private void ConfigurePurchaseOrderLine(EntityTypeBuilder<PurchaseOrderLine> e)
    {
        ConfigureAuditable(e, "purchase_order_lines");
        e.Property(x => x.PoId).HasColumnName("po_id");
        e.Property(x => x.SkuId).HasColumnName("sku_id");
        e.Property(x => x.UomId).HasColumnName("uom_id");
        e.Property(x => x.QtyOrdered).HasColumnName("qty_ordered").HasColumnType("numeric(18,4)");
        e.Property(x => x.QtyReceived).HasColumnName("qty_received").HasColumnType("numeric(18,4)");
        e.Property(x => x.UnitCost).HasColumnName("unit_cost").HasColumnType("numeric(18,2)");
        e.Property(x => x.LineTotal).HasColumnName("line_total").HasColumnType("numeric(18,2)");
        e.HasOne<PurchaseOrder>()
            .WithMany()
            .HasForeignKey(x => x.PoId)
            .OnDelete(DeleteBehavior.Restrict);
        e.HasIndex(x => x.PoId);
        e.HasIndex(x => x.SkuId);
        e.HasIndex(x => x.TenantId);
    }

    private void ConfigureGoodsReceipt(EntityTypeBuilder<GoodsReceipt> e)
    {
        ConfigureAuditable(e, "goods_receipts", tb => tb.HasCheckConstraint("CK_GoodsReceipts_Status", "status IN ('DRAFT', 'QC_PENDING', 'POSTED', 'REJECTED')"));
        e.Property(x => x.GrnNumber).HasColumnName("grn_number");
        e.Property(x => x.PoId).HasColumnName("po_id");
        e.Property(x => x.StoreId).HasColumnName("store_id");
        e.Property(x => x.ReceivedDate).HasColumnName("received_date").HasColumnType("date");
        e.Property(x => x.Status).HasColumnName("status");
        e.Property(x => x.IdempotencyKey).HasColumnName("idempotency_key");
        e.HasOne<PurchaseOrder>()
            .WithMany()
            .HasForeignKey(x => x.PoId)
            .OnDelete(DeleteBehavior.Restrict);
        e.HasIndex(x => x.GrnNumber).IsUnique();
        e.HasIndex(x => x.IdempotencyKey).IsUnique();
        e.HasIndex(x => new { x.TenantId, x.Status });
        e.HasIndex(x => x.PoId);
        e.HasIndex(x => x.TenantId);
    }

    private void ConfigureGoodsReceiptLine(EntityTypeBuilder<GoodsReceiptLine> e)
    {
        ConfigureAuditable(e, "goods_receipt_lines", tb => tb.HasCheckConstraint("CK_GoodsReceiptLines_QcStatus", "qc_status IN ('PENDING', 'PASS', 'FAIL')"));
        e.Property(x => x.GrnId).HasColumnName("grn_id");
        e.Property(x => x.PoLineId).HasColumnName("po_line_id");
        e.Property(x => x.SkuId).HasColumnName("sku_id");
        e.Property(x => x.QtyReceived).HasColumnName("qty_received").HasColumnType("numeric(18,4)");
        e.Property(x => x.QtyAccepted).HasColumnName("qty_accepted").HasColumnType("numeric(18,4)");
        e.Property(x => x.QtyRejected).HasColumnName("qty_rejected").HasColumnType("numeric(18,4)");
        e.Property(x => x.BatchId).HasColumnName("batch_id");
        e.Property(x => x.QcStatus).HasColumnName("qc_status");
        e.HasOne<GoodsReceipt>()
            .WithMany()
            .HasForeignKey(x => x.GrnId)
            .OnDelete(DeleteBehavior.Restrict);
        e.HasOne<PurchaseOrderLine>()
            .WithMany()
            .HasForeignKey(x => x.PoLineId)
            .OnDelete(DeleteBehavior.Restrict);
        e.HasIndex(x => x.GrnId);
        e.HasIndex(x => x.PoLineId);
        e.HasIndex(x => x.TenantId);
    }

    private void ConfigureSupplierInvoice(EntityTypeBuilder<SupplierInvoice> e)
    {
        ConfigureAuditable(e, "supplier_invoices", tb => tb.HasCheckConstraint("CK_SupplierInvoices_Status", "status IN ('RECEIVED', 'MATCHED', 'MISMATCHED', 'APPROVED', 'PAID')"));
        e.Property(x => x.InvoiceNumber).HasColumnName("invoice_number");
        e.Property(x => x.SupplierId).HasColumnName("supplier_id");
        e.Property(x => x.PoId).HasColumnName("po_id");
        e.Property(x => x.InvoiceDate).HasColumnName("invoice_date").HasColumnType("date");
        e.Property(x => x.Amount).HasColumnName("amount").HasColumnType("numeric(18,2)");
        e.Property(x => x.TaxAmount).HasColumnName("tax_amount").HasColumnType("numeric(18,2)");
        e.Property(x => x.Status).HasColumnName("status");
        e.HasOne<Supplier>()
            .WithMany()
            .HasForeignKey(x => x.SupplierId)
            .OnDelete(DeleteBehavior.Restrict);
        e.HasOne<PurchaseOrder>()
            .WithMany()
            .HasForeignKey(x => x.PoId)
            .OnDelete(DeleteBehavior.Restrict);
        // Slice 12: duplicate guard scoped to supplier + invoice number.
        e.HasIndex(x => new { x.TenantId, x.SupplierId, x.InvoiceNumber }).IsUnique();
        e.HasIndex(x => new { x.TenantId, x.Status });
        e.HasIndex(x => x.SupplierId);
        e.HasIndex(x => x.PoId);
        e.HasIndex(x => x.TenantId);
    }

    private void ConfigureThreeWayMatch(EntityTypeBuilder<ThreeWayMatch> e)
    {
        ConfigureAuditable(e, "three_way_matches", tb => tb.HasCheckConstraint("CK_ThreeWayMatches_Status", "status IN ('MATCHED', 'MISMATCH')"));
        e.Property(x => x.PoId).HasColumnName("po_id");
        e.Property(x => x.GrnId).HasColumnName("grn_id");
        e.Property(x => x.InvoiceId).HasColumnName("invoice_id");
        e.Property(x => x.Status).HasColumnName("status");
        e.Property(x => x.VarianceAmount).HasColumnName("variance_amount").HasColumnType("numeric(18,2)");
        e.Property(x => x.ResolvedBy).HasColumnName("resolved_by");
        e.Property(x => x.AutoMatched).HasColumnName("auto_matched");
        e.Property(x => x.ToleranceApplied).HasColumnName("tolerance_applied").HasColumnType("numeric(18,2)");
        e.Ignore(x => x.IsResolved);
        e.HasOne<PurchaseOrder>()
            .WithMany()
            .HasForeignKey(x => x.PoId)
            .OnDelete(DeleteBehavior.Restrict);
        e.HasOne<GoodsReceipt>()
            .WithMany()
            .HasForeignKey(x => x.GrnId)
            .OnDelete(DeleteBehavior.Restrict);
        e.HasOne<SupplierInvoice>()
            .WithMany()
            .HasForeignKey(x => x.InvoiceId)
            .OnDelete(DeleteBehavior.Restrict);
        e.HasIndex(x => new { x.TenantId, x.PoId, x.GrnId, x.InvoiceId }).IsUnique();
        e.HasIndex(x => x.PoId);
        e.HasIndex(x => x.InvoiceId);
        e.HasIndex(x => x.TenantId);
    }

    private void ConfigureSupplierReturn(EntityTypeBuilder<SupplierReturn> e)
    {
        ConfigureAuditable(e, "supplier_returns", tb => tb.HasCheckConstraint("CK_SupplierReturns_Status", "status IN ('DRAFT', 'APPROVED', 'COMPLETED')"));
        e.Property(x => x.GrnId).HasColumnName("grn_id");
        // Copied from the GRN at create (integration pass §8 L11): the store
        // the returned goods leave. Existing databases need the backfill
        // ALTER in PROCUREMENT_EXIT_CHECK before this code runs.
        e.Property(x => x.StoreId).HasColumnName("store_id");
        e.Property(x => x.SkuId).HasColumnName("sku_id");
        e.Property(x => x.Qty).HasColumnName("qty").HasColumnType("numeric(18,4)");
        e.Property(x => x.ReasonCode).HasColumnName("reason_code");
        e.Property(x => x.Status).HasColumnName("status");
        e.HasOne<GoodsReceipt>()
            .WithMany()
            .HasForeignKey(x => x.GrnId)
            .OnDelete(DeleteBehavior.Restrict);
        e.HasIndex(x => x.GrnId);
        e.HasIndex(x => x.TenantId);
    }


    private void ConfigureSlice12(ModelBuilder modelBuilder)
    {
        var term = modelBuilder.Entity<SupplierPriceTerm>();
        ConfigureAuditable(term, "supplier_price_terms");
        term.Property(x => x.SupplierId).HasColumnName("supplier_id");
        term.Property(x => x.SkuId).HasColumnName("sku_id");
        term.Property(x => x.UnitPrice).HasColumnName("unit_price").HasColumnType("numeric(18,2)");
        term.Property(x => x.Moq).HasColumnName("moq").HasColumnType("numeric(18,4)");
        term.Property(x => x.LeadTimeDays).HasColumnName("lead_time_days");
        term.Property(x => x.EffectiveFrom).HasColumnName("effective_from");
        term.Property(x => x.EffectiveTo).HasColumnName("effective_to");
        term.HasOne<Supplier>().WithMany().HasForeignKey(x => x.SupplierId)
            .OnDelete(DeleteBehavior.Restrict);
        term.HasIndex(x => new { x.TenantId, x.SupplierId, x.SkuId });

        var tolerance = modelBuilder.Entity<MatchToleranceConfig>();
        ConfigureAuditable(tolerance, "match_tolerance_configs");
        tolerance.Property(x => x.AmountTolerance).HasColumnName("amount_tolerance").HasColumnType("numeric(18,2)");
        tolerance.Property(x => x.PercentTolerance).HasColumnName("percent_tolerance").HasColumnType("numeric(5,2)");
        tolerance.Property(x => x.TaxTolerance).HasColumnName("tax_tolerance").HasColumnType("numeric(18,2)");
        tolerance.HasIndex(x => x.TenantId).IsUnique();
    }

    private void ConfigureOutbox(EntityTypeBuilder<OutboxEvent> e)
    {
        e.ToTable("outbox_events", "procurement", tb => tb.HasCheckConstraint("CK_OutboxEvents_Status", "status IN ('PENDING', 'PUBLISHED', 'FAILED')"));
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
        // Mirrors 04_procurement.sql: inbox CHECK ('RECEIVED', 'PROCESSED',
        // 'FAILED'), default 'RECEIVED' — the same as Identity/Catalog and
        // the Shared Kernel InboxEvent default. (Fixed 2026-12-04: the SQL
        // originally said PENDING here and in 05–07/12–16; aligned to
        // RECEIVED at source because the kernel default would have failed
        // those CHECKs the moment a consumer wrote an inbox row.)
        e.ToTable("inbox_events", "procurement", tb => tb.HasCheckConstraint("CK_InboxEvents_Status", "status IN ('RECEIVED', 'PROCESSED', 'FAILED')"));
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
