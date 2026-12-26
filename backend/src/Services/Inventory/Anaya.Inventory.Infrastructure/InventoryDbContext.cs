using Anaya.Inventory.Application;
using Anaya.Inventory.Application.Repositories;
using Anaya.Inventory.Domain;
using Anaya.Shared.Kernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Anaya.Inventory.Infrastructure;

/// <summary>
/// Maps to the existing tables created by sql/06_inventory.sql. The schema is managed
/// by those SQL files (Babi runs them); this context NEVER calls EnsureCreated or
/// Migrate, and there are no EF migrations in this service.
///
/// Cross-service references (catalog.skus, catalog.uoms, identity.stores) are
/// plain uuid columns with no FK — the only in-service FK is
/// cycle_count_lines.cycle_count_id → cycle_counts.
///
/// Two entities do NOT use ConfigureAuditable: InventoryLedger is append-only
/// (IHasTenant + IHasCreatedAt only — the table has no updated_at / version
/// columns), and StockBalance / CycleCountLine carry database-generated
/// columns (available_qty, variance_qty) mapped as computed, never assigned
/// in code.
/// </summary>
public sealed class InventoryDbContext : DbContext, IInventoryDbContext, IUnitOfWork
{
    private readonly ITenantProvider _tenantProvider;

    public InventoryDbContext(DbContextOptions<InventoryDbContext> options, ITenantProvider tenantProvider)
        : base(options)
    {
        _tenantProvider = tenantProvider;
    }

    public DbSet<Batch> Batches => Set<Batch>();
    public DbSet<InventoryLedger> InventoryLedger => Set<InventoryLedger>();
    public DbSet<StockBalance> StockBalances => Set<StockBalance>();
    public DbSet<StockReservation> StockReservations => Set<StockReservation>();
    public DbSet<StockAllocation> StockAllocations => Set<StockAllocation>();
    public DbSet<StockAdjustment> StockAdjustments => Set<StockAdjustment>();
    public DbSet<CycleCount> CycleCounts => Set<CycleCount>();
    public DbSet<CycleCountLine> CycleCountLines => Set<CycleCountLine>();
    public DbSet<ReasonCode> ReasonCodes => Set<ReasonCode>();
    public DbSet<BatchBalance> BatchBalances => Set<BatchBalance>();
    public DbSet<StockValuation> StockValuations => Set<StockValuation>();
    public DbSet<CogsSnapshot> CogsSnapshots => Set<CogsSnapshot>();
    public DbSet<AllocationPolicy> AllocationPolicies => Set<AllocationPolicy>();
    public DbSet<SkuStockPolicy> SkuStockPolicies => Set<SkuStockPolicy>();
    public DbSet<SerialUnit> SerialUnits => Set<SerialUnit>();
    public DbSet<OutboxEvent> OutboxEvents => Set<OutboxEvent>();
    public DbSet<InboxEvent> InboxEvents => Set<InboxEvent>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ConfigureBatch(modelBuilder.Entity<Batch>());
        ConfigureInventoryLedger(modelBuilder.Entity<InventoryLedger>());
        ConfigureStockBalance(modelBuilder.Entity<StockBalance>());
        ConfigureStockReservation(modelBuilder.Entity<StockReservation>());
        ConfigureStockAllocation(modelBuilder.Entity<StockAllocation>());
        ConfigureStockAdjustment(modelBuilder.Entity<StockAdjustment>());
        ConfigureCycleCount(modelBuilder.Entity<CycleCount>());
        ConfigureCycleCountLine(modelBuilder.Entity<CycleCountLine>());
        ConfigureReasonCode(modelBuilder.Entity<ReasonCode>());
        ConfigureBatchBalance(modelBuilder.Entity<BatchBalance>());
        ConfigureStockValuation(modelBuilder.Entity<StockValuation>());
        ConfigureCogsSnapshot(modelBuilder.Entity<CogsSnapshot>());
        ConfigureAllocationPolicy(modelBuilder.Entity<AllocationPolicy>());
        ConfigureSkuStockPolicy(modelBuilder.Entity<SkuStockPolicy>());
        ConfigureSerialUnit(modelBuilder.Entity<SerialUnit>());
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
        entity.ToTable(table, "inventory", tb => tableConfig?.Invoke(tb));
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

    private void ConfigureBatch(EntityTypeBuilder<Batch> e)
    {
        ConfigureAuditable(e, "batches", tb => tb.HasCheckConstraint("CK_Batches_Status", "status IN ('ACTIVE', 'EXPIRED', 'RECALLED', 'DISPOSED')"));
        e.Property(x => x.SkuId).HasColumnName("sku_id");
        e.Property(x => x.BatchCode).HasColumnName("batch_code");
        e.Property(x => x.ManufacturingDate).HasColumnName("manufacturing_date").HasColumnType("date");
        e.Property(x => x.ExpiryDate).HasColumnName("expiry_date").HasColumnType("date");
        e.Property(x => x.Status).HasColumnName("status");
        e.HasIndex(x => new { x.TenantId, x.SkuId, x.BatchCode }).IsUnique();
        e.HasIndex(x => x.SkuId);
        e.HasIndex(x => new { x.TenantId, x.Status });
    }

    /// <summary>
    /// Append-only ledger: IHasTenant + IHasCreatedAt only. No updated_at /
    /// version columns exist in the table, so this must NOT use
    /// ConfigureAuditable. Rows are never updated or deleted; a correction is
    /// a new reversing movement.
    /// </summary>
    private void ConfigureInventoryLedger(EntityTypeBuilder<InventoryLedger> e)
    {
        e.ToTable("inventory_ledger", "inventory", tb => tb.HasCheckConstraint("CK_InventoryLedger_MovementType", "movement_type IN ('IN', 'OUT', 'TRANSFER_IN', 'TRANSFER_OUT', 'ADJUSTMENT')"));
        e.HasKey("Id");
        e.Property<Guid>("Id").HasColumnName("id").HasDefaultValueSql("gen_random_uuid()");
        e.Property(x => x.TenantId).HasColumnName("tenant_id");
        e.Property(x => x.SkuId).HasColumnName("sku_id");
        e.Property(x => x.StoreId).HasColumnName("store_id");
        e.Property(x => x.DocumentType).HasColumnName("document_type");
        e.Property(x => x.DocumentId).HasColumnName("document_id");
        e.Property(x => x.DocumentNumber).HasColumnName("document_number");
        e.Property(x => x.MovementType).HasColumnName("movement_type");
        e.Property(x => x.Qty).HasColumnName("qty").HasColumnType("numeric(18,4)");
        e.Property(x => x.UomId).HasColumnName("uom_id");
        e.Property(x => x.BatchId).HasColumnName("batch_id");
        e.Property(x => x.IdempotencyKey).HasColumnName("idempotency_key");
        e.Property(x => x.CreatedAt).HasColumnName("created_at");
        e.HasQueryFilter(x => x.TenantId == _tenantProvider.TenantId);
        e.HasIndex(x => new { x.SkuId, x.StoreId });
        e.HasIndex(x => new { x.DocumentType, x.DocumentId });
        e.HasIndex(x => x.BatchId);
        e.HasIndex(x => x.IdempotencyKey).IsUnique();
    }

    private void ConfigureStockBalance(EntityTypeBuilder<StockBalance> e)
    {
        ConfigureAuditable(e, "stock_balances");
        e.Property(x => x.SkuId).HasColumnName("sku_id");
        e.Property(x => x.StoreId).HasColumnName("store_id");
        e.Property(x => x.PhysicalQty).HasColumnName("physical_qty").HasColumnType("numeric(18,4)");
        e.Property(x => x.ReservedQty).HasColumnName("reserved_qty").HasColumnType("numeric(18,4)");
        e.Property(x => x.AllocatedQty).HasColumnName("allocated_qty").HasColumnType("numeric(18,4)");
        e.Property(x => x.QuarantinedQty).HasColumnName("quarantined_qty").HasColumnType("numeric(18,4)");
        e.Property(x => x.InTransitQty).HasColumnName("in_transit_qty").HasColumnType("numeric(18,4)");
        // Database-generated: physical − reserved − allocated − quarantined.
        // Mapped as computed (stored) — EF never sends it on INSERT/UPDATE
        // and no code ever assigns it.
        e.Property(x => x.AvailableQty).HasColumnName("available_qty")
            .HasColumnType("numeric(18,4)")
            .HasComputedColumnSql("physical_qty - reserved_qty - allocated_qty - quarantined_qty", stored: true);
        e.HasIndex(x => new { x.TenantId, x.SkuId, x.StoreId }).IsUnique();
        e.HasIndex(x => x.SkuId);
    }

    private void ConfigureStockReservation(EntityTypeBuilder<StockReservation> e)
    {
        ConfigureAuditable(e, "stock_reservations", tb =>
        {
            tb.HasCheckConstraint("CK_StockReservations_SourceType", "source_type IN ('POS', 'B2B', 'OMS')");
            tb.HasCheckConstraint("CK_StockReservations_Status", "status IN ('ACTIVE', 'RELEASED', 'CONSUMED', 'EXPIRED')");
            tb.HasCheckConstraint("CK_StockReservations_QtyConsumed", "qty_consumed >= 0 AND qty_consumed <= qty");
        });
        e.Property(x => x.SkuId).HasColumnName("sku_id");
        e.Property(x => x.StoreId).HasColumnName("store_id");
        e.Property(x => x.SourceType).HasColumnName("source_type");
        e.Property(x => x.SourceId).HasColumnName("source_id");
        e.Property(x => x.Qty).HasColumnName("qty").HasColumnType("numeric(18,4)");
        e.Property(x => x.QtyConsumed).HasColumnName("qty_consumed").HasColumnType("numeric(18,4)");
        e.Property(x => x.QtyReleased).HasColumnName("qty_released").HasColumnType("numeric(18,4)");
        e.Ignore(x => x.RemainingQty); // computed in the domain: qty - qty_consumed
        e.Property(x => x.Status).HasColumnName("status");
        e.Property(x => x.ExpiresAt).HasColumnName("expires_at");
        e.HasIndex(x => new { x.SkuId, x.StoreId });
        e.HasIndex(x => new { x.SourceType, x.SourceId });
        e.HasIndex(x => new { x.TenantId, x.Status });
    }

    private void ConfigureStockAllocation(EntityTypeBuilder<StockAllocation> e)
    {
        ConfigureAuditable(e, "stock_allocations", tb => tb.HasCheckConstraint("CK_StockAllocations_Status", "status IN ('DRAFT', 'APPROVED', 'COMPLETED', 'CANCELLED', 'DISPATCHED', 'PARTIALLY_RECEIVED', 'RECEIVED')"));
        e.Property(x => x.SkuId).HasColumnName("sku_id");
        e.Property(x => x.FromStoreId).HasColumnName("from_store_id");
        e.Property(x => x.ToStoreId).HasColumnName("to_store_id");
        e.Property(x => x.Channel).HasColumnName("channel");
        e.Property(x => x.Qty).HasColumnName("qty").HasColumnType("numeric(18,4)");
        e.Property(x => x.Status).HasColumnName("status");
        e.Property(x => x.AtpRuleRef).HasColumnName("atp_rule_ref");
        e.Property(x => x.QtyDispatched).HasColumnName("qty_dispatched").HasColumnType("numeric(18,4)");
        e.Property(x => x.QtyReceived).HasColumnName("qty_received").HasColumnType("numeric(18,4)");
        e.Property(x => x.VarianceQty).HasColumnName("variance_qty").HasColumnType("numeric(18,4)");
        e.Property(x => x.DispatchedAt).HasColumnName("dispatched_at");
        e.Property(x => x.ReceivedAt).HasColumnName("received_at");
        e.HasIndex(x => x.SkuId);
        e.HasIndex(x => new { x.TenantId, x.Status });
    }

    private void ConfigureStockAdjustment(EntityTypeBuilder<StockAdjustment> e)
    {
        ConfigureAuditable(e, "stock_adjustments", tb => tb.HasCheckConstraint("CK_StockAdjustments_Status", "status IN ('DRAFT', 'PENDING_APPROVAL', 'APPROVED', 'POSTED', 'REJECTED')"));
        e.Property(x => x.SkuId).HasColumnName("sku_id");
        e.Property(x => x.StoreId).HasColumnName("store_id");
        e.Property(x => x.QtyDelta).HasColumnName("qty_delta").HasColumnType("numeric(18,4)");
        e.Property(x => x.ReasonCode).HasColumnName("reason_code");
        e.Property(x => x.Status).HasColumnName("status");
        e.Property(x => x.ApprovedBy).HasColumnName("approved_by");
        e.Property(x => x.BatchId).HasColumnName("batch_id");
        e.Ignore(x => x.RequiresHighTierApproval);
        e.HasIndex(x => new { x.SkuId, x.StoreId });
        e.HasIndex(x => new { x.TenantId, x.Status });
    }

    private void ConfigureCycleCount(EntityTypeBuilder<CycleCount> e)
    {
        ConfigureAuditable(e, "cycle_counts", tb => tb.HasCheckConstraint("CK_CycleCounts_Status", "status IN ('DRAFT', 'IN_PROGRESS', 'COMPLETED', 'POSTED')"));
        e.Property(x => x.StoreId).HasColumnName("store_id");
        e.Property(x => x.CountDate).HasColumnName("count_date").HasColumnType("date");
        e.Property(x => x.Status).HasColumnName("status");
        e.Property(x => x.CountedBy).HasColumnName("counted_by");
        e.Property(x => x.PostedBy).HasColumnName("posted_by");
        e.HasIndex(x => x.StoreId);
        e.HasIndex(x => new { x.TenantId, x.Status });
    }

    private void ConfigureCycleCountLine(EntityTypeBuilder<CycleCountLine> e)
    {
        ConfigureAuditable(e, "cycle_count_lines");
        e.Property(x => x.CycleCountId).HasColumnName("cycle_count_id");
        e.Property(x => x.SkuId).HasColumnName("sku_id");
        e.Property(x => x.SystemQty).HasColumnName("system_qty").HasColumnType("numeric(18,4)");
        e.Property(x => x.CountedQty).HasColumnName("counted_qty").HasColumnType("numeric(18,4)");
        e.Property(x => x.BatchId).HasColumnName("batch_id");
        e.Property(x => x.RecountCount).HasColumnName("recount_count");
        e.Ignore(x => x.IsOutOfTolerance);
        // Database-generated: counted − system. Mapped as computed (stored).
        e.Property(x => x.VarianceQty).HasColumnName("variance_qty")
            .HasColumnType("numeric(18,4)")
            .HasComputedColumnSql("counted_qty - system_qty", stored: true);
        e.HasOne<CycleCount>()
            .WithMany()
            .HasForeignKey(x => x.CycleCountId)
            .OnDelete(DeleteBehavior.Restrict);
        e.HasIndex(x => x.CycleCountId);
        e.HasIndex(x => x.SkuId);
    }

    private void ConfigureReasonCode(EntityTypeBuilder<ReasonCode> e)
    {
        ConfigureAuditable(e, "reason_codes", tb => tb.HasCheckConstraint("CK_ReasonCodes_Category", "category IN ('RETURN', 'ADJUSTMENT', 'SCRAP', 'DAMAGE')"));
        e.Property(x => x.Code).HasColumnName("code");
        e.Property(x => x.Category).HasColumnName("category");
        e.Property(x => x.Description).HasColumnName("description");
        e.HasIndex(x => new { x.TenantId, x.Code }).IsUnique();
        e.HasIndex(x => new { x.TenantId, x.Category });
    }

    private void ConfigureBatchBalance(EntityTypeBuilder<BatchBalance> e)
    {
        ConfigureAuditable(e, "batch_balances", tb =>
        {
            tb.HasCheckConstraint("CK_BatchBalances_Qty", "qty >= 0 AND quarantined_qty >= 0 AND quarantined_qty <= qty");
        });
        e.Property(x => x.SkuId).HasColumnName("sku_id");
        e.Property(x => x.StoreId).HasColumnName("store_id");
        e.Property(x => x.BatchId).HasColumnName("batch_id");
        e.Property(x => x.Qty).HasColumnName("qty").HasColumnType("numeric(18,4)");
        e.Property(x => x.QuarantinedQty).HasColumnName("quarantined_qty").HasColumnType("numeric(18,4)");
        e.Ignore(x => x.AvailableQty);
        e.HasIndex(x => new { x.TenantId, x.SkuId, x.StoreId, x.BatchId }).IsUnique();
        e.HasIndex(x => x.BatchId);
    }
    private void ConfigureStockValuation(EntityTypeBuilder<StockValuation> e)
    {
        ConfigureAuditable(e, "stock_valuations");
        e.Property(x => x.SkuId).HasColumnName("sku_id");
        e.Property(x => x.StoreId).HasColumnName("store_id");
        e.Property(x => x.QtyOnHand).HasColumnName("qty_on_hand").HasColumnType("numeric(18,4)");
        e.Property(x => x.WeightedAverageCost).HasColumnName("weighted_average_cost").HasColumnType("numeric(18,4)");
        e.Ignore(x => x.TotalValue);
        e.HasIndex(x => new { x.TenantId, x.SkuId, x.StoreId }).IsUnique();
    }
    private void ConfigureCogsSnapshot(EntityTypeBuilder<CogsSnapshot> e)
    {
        e.ToTable("cogs_snapshots", "inventory");
        e.HasKey("Id");
        e.Property<Guid>("Id").HasColumnName("id").HasDefaultValueSql("gen_random_uuid()");
        e.Property(x => x.TenantId).HasColumnName("tenant_id");
        e.Property(x => x.SkuId).HasColumnName("sku_id");
        e.Property(x => x.StoreId).HasColumnName("store_id");
        e.Property(x => x.DocumentType).HasColumnName("document_type");
        e.Property(x => x.DocumentId).HasColumnName("document_id");
        e.Property(x => x.Qty).HasColumnName("qty").HasColumnType("numeric(18,4)");
        e.Property(x => x.UnitCost).HasColumnName("unit_cost").HasColumnType("numeric(18,4)");
        e.Property(x => x.Amount).HasColumnName("amount").HasColumnType("numeric(18,4)");
        e.Property(x => x.CostKnown).HasColumnName("cost_known");
        e.Property(x => x.CreatedAt).HasColumnName("created_at");
        e.HasQueryFilter(x => x.TenantId == _tenantProvider.TenantId);
        e.HasIndex(x => new { x.SkuId, x.StoreId });
    }
    private void ConfigureAllocationPolicy(EntityTypeBuilder<AllocationPolicy> e)
    {
        ConfigureAuditable(e, "allocation_policies");
        e.Property(x => x.Channel).HasColumnName("channel");
        e.Property(x => x.StoreId).HasColumnName("store_id");
        e.Property(x => x.ChannelPriority).HasColumnName("channel_priority");
        e.Property(x => x.SafetyStockQty).HasColumnName("safety_stock_qty").HasColumnType("numeric(18,4)");
        e.Property(x => x.AllowOverAllocation).HasColumnName("allow_over_allocation");
        e.HasIndex(x => new { x.TenantId, x.Channel, x.StoreId });
    }

    private void ConfigureSkuStockPolicy(EntityTypeBuilder<SkuStockPolicy> e)
    {
        ConfigureAuditable(e, "sku_stock_policies");
        e.Property(x => x.SkuId).HasColumnName("sku_id");
        e.Property(x => x.BatchTracked).HasColumnName("batch_tracked");
        e.Property(x => x.SerialTracked).HasColumnName("serial_tracked");
        e.Property(x => x.PickPolicy).HasColumnName("pick_policy");
        e.Property(x => x.ExpiryAlertDays).HasColumnName("expiry_alert_days");
        e.Property(x => x.ExpiryBlockSale).HasColumnName("expiry_block_sale");
        e.Property(x => x.RecallTraceEnabled).HasColumnName("recall_trace_enabled");
        e.HasIndex(x => new { x.TenantId, x.SkuId }).IsUnique();
    }

    private void ConfigureSerialUnit(EntityTypeBuilder<SerialUnit> e)
    {
        ConfigureAuditable(e, "serial_units", tb => tb.HasCheckConstraint(
            "CK_SerialUnits_Status",
            "status IN ('IN_STOCK','RESERVED','SOLD','RETURNED','QUARANTINE','SCRAPPED')"));
        e.Property(x => x.SkuId).HasColumnName("sku_id");
        e.Property(x => x.SerialNumber).HasColumnName("serial_number");
        e.Property(x => x.StoreId).HasColumnName("store_id");
        e.Property(x => x.BatchId).HasColumnName("batch_id");
        e.Property(x => x.LocationId).HasColumnName("location_id");
        e.Property(x => x.Status).HasColumnName("status");
        e.Property(x => x.Reference).HasColumnName("reference");
        e.HasIndex(x => new { x.TenantId, x.SerialNumber }).IsUnique();
        e.HasIndex(x => new { x.TenantId, x.SkuId, x.Status });
        e.HasIndex(x => new { x.TenantId, x.StoreId, x.Status });
    }

    private void ConfigureOutbox(EntityTypeBuilder<OutboxEvent> e)
    {
        e.ToTable("outbox_events", "inventory", tb => tb.HasCheckConstraint("CK_OutboxEvents_Status", "status IN ('PENDING', 'PUBLISHED', 'FAILED')"));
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
        // Mirrors 06_inventory.sql: inbox CHECK ('RECEIVED', 'PROCESSED',
        // 'FAILED'), default 'RECEIVED' — the same as Identity/Catalog/
        // Procurement/Production and the Shared Kernel InboxEvent default.
        e.ToTable("inbox_events", "inventory", tb => tb.HasCheckConstraint("CK_InboxEvents_Status", "status IN ('RECEIVED', 'PROCESSED', 'FAILED')"));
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
