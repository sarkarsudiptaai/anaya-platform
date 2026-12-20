using Anaya.Production.Application;
using Anaya.Production.Application.Repositories;
using Anaya.Production.Domain;
using Anaya.Shared.Kernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Anaya.Production.Infrastructure;

/// <summary>
/// Maps to the existing tables created by sql/05_production.sql. The schema is managed
/// by those SQL files (Babi runs them); this context NEVER calls EnsureCreated or
/// Migrate, and there are no EF migrations in this service.
///
/// Cross-service references (catalog.skus, catalog.uoms, inventory.batches,
/// procurement.suppliers) are plain uuid columns with no FK — only in-service FKs
/// are configured here.
///
/// Note on boms.version: the SQL comment says the version column IS the bill
/// version, so there is no separate row version column. The entity maps it like
/// every other IAuditable.Version; the BOM versioning semantics belong to the
/// domain, not to this mapping.
/// </summary>
public sealed class ProductionDbContext : DbContext, IProductionDbContext, IUnitOfWork
{
    private readonly ITenantProvider _tenantProvider;

    public ProductionDbContext(DbContextOptions<ProductionDbContext> options, ITenantProvider tenantProvider)
        : base(options)
    {
        _tenantProvider = tenantProvider;
    }

    public DbSet<Bom> Boms => Set<Bom>();
    public DbSet<BomLine> BomLines => Set<BomLine>();
    public DbSet<WorkCentre> WorkCentres => Set<WorkCentre>();
    public DbSet<WorkOrder> WorkOrders => Set<WorkOrder>();
    public DbSet<RawMaterialIssue> RawMaterialIssues => Set<RawMaterialIssue>();
    public DbSet<ProductionReceipt> ProductionReceipts => Set<ProductionReceipt>();
    public DbSet<QcInspection> QcInspections => Set<QcInspection>();
    public DbSet<ByProduct> ByProducts => Set<ByProduct>();
    public DbSet<ScrapRecord> ScrapRecords => Set<ScrapRecord>();
    public DbSet<Subcontractor> Subcontractors => Set<Subcontractor>();
    public DbSet<SubcontractOrder> SubcontractOrders => Set<SubcontractOrder>();
    public DbSet<ProductionCost> ProductionCosts => Set<ProductionCost>();
    public DbSet<RoutingOperation> RoutingOperations => Set<RoutingOperation>();
    public DbSet<SubcontractLeg> SubcontractLegs => Set<SubcontractLeg>();
    public DbSet<ProductionActual> ProductionActuals => Set<ProductionActual>();
    public DbSet<OutboxEvent> OutboxEvents => Set<OutboxEvent>();
    public DbSet<InboxEvent> InboxEvents => Set<InboxEvent>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ConfigureBom(modelBuilder.Entity<Bom>());
        ConfigureBomLine(modelBuilder.Entity<BomLine>());
        ConfigureWorkCentre(modelBuilder.Entity<WorkCentre>());
        ConfigureWorkOrder(modelBuilder.Entity<WorkOrder>());
        ConfigureRawMaterialIssue(modelBuilder.Entity<RawMaterialIssue>());
        ConfigureProductionReceipt(modelBuilder.Entity<ProductionReceipt>());
        ConfigureQcInspection(modelBuilder.Entity<QcInspection>());
        ConfigureByProduct(modelBuilder.Entity<ByProduct>());
        ConfigureScrapRecord(modelBuilder.Entity<ScrapRecord>());
        ConfigureSubcontractor(modelBuilder.Entity<Subcontractor>());
        ConfigureSubcontractOrder(modelBuilder.Entity<SubcontractOrder>());
        ConfigureProductionCost(modelBuilder.Entity<ProductionCost>());
        ConfigureSlice13(modelBuilder);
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
                else if (entry.Entity is Bom bom)
                {
                    // Bom is deliberately NOT IAuditable: Version is the BILL
                    // version (business meaning) and must never be stamped or
                    // incremented here. UpdatedAt only.
                    bom.UpdatedAt = now;
                }
            }
            else if (entry.State == EntityState.Modified)
            {
                if (entry.Entity is IAuditable modified)
                {
                    modified.UpdatedAt = now;
                    modified.Version++;
                }
                else if (entry.Entity is Bom bom)
                {
                    bom.UpdatedAt = now;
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
        entity.ToTable(table, "production", tb => tableConfig?.Invoke(tb));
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

    /// <summary>
    /// Bom is deliberately NOT IAuditable (see Bom.cs): Version is the BILL
    /// version and must never be auto-stamped or incremented. Same columns,
    /// tenant filter and key as ConfigureAuditable, but configured explicitly.
    /// </summary>
    private void ConfigureBomExplicit(EntityTypeBuilder<Bom> entity, string table, Action<TableBuilder>? tableConfig)
    {
        entity.ToTable(table, "production", tb => tableConfig?.Invoke(tb));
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

    private void ConfigureBom(EntityTypeBuilder<Bom> e)
    {
        ConfigureBomExplicit(e, "boms", tb => tb.HasCheckConstraint("CK_Boms_Status", "status IN ('DRAFT', 'ACTIVE', 'ARCHIVED')"));
        e.Property(x => x.FgSkuId).HasColumnName("fg_sku_id");
        e.Property(x => x.Status).HasColumnName("status");
        e.Property(x => x.EffectiveFrom).HasColumnName("effective_from").HasColumnType("date");
        e.HasIndex(x => new { x.TenantId, x.FgSkuId, x.Version }).IsUnique();
        e.HasIndex(x => x.FgSkuId);
        e.HasIndex(x => x.TenantId);
    }

    private void ConfigureBomLine(EntityTypeBuilder<BomLine> e)
    {
        ConfigureAuditable(e, "bom_lines");
        e.Property(x => x.BomId).HasColumnName("bom_id");
        e.Property(x => x.RawSkuId).HasColumnName("raw_sku_id");
        e.Property(x => x.UomId).HasColumnName("uom_id");
        e.Property(x => x.QtyPerUnit).HasColumnName("qty_per_unit").HasColumnType("numeric(18,4)");
        e.Property(x => x.ScrapPct).HasColumnName("scrap_pct").HasColumnType("numeric(5,2)");
        e.HasOne<Bom>()
            .WithMany()
            .HasForeignKey(x => x.BomId)
            .OnDelete(DeleteBehavior.Restrict);
        e.HasIndex(x => x.BomId);
        e.HasIndex(x => x.RawSkuId);
        e.HasIndex(x => x.TenantId);
    }

    private void ConfigureWorkCentre(EntityTypeBuilder<WorkCentre> e)
    {
        ConfigureAuditable(e, "work_centres");
        e.Property(x => x.Code).HasColumnName("code");
        e.Property(x => x.Name).HasColumnName("name");
        e.Property(x => x.CapacityPerDay).HasColumnName("capacity_per_day").HasColumnType("numeric(18,4)");
        e.Property(x => x.CalendarJson).HasColumnName("calendar").HasColumnType("jsonb");
        e.HasIndex(x => new { x.TenantId, x.Code }).IsUnique();
        e.HasIndex(x => x.TenantId);
    }

    private void ConfigureWorkOrder(EntityTypeBuilder<WorkOrder> e)
    {
        ConfigureAuditable(e, "work_orders", tb => tb.HasCheckConstraint("CK_WorkOrders_Status", "status IN ('DRAFT', 'RELEASED', 'IN_PROGRESS', 'QC_PENDING', 'COMPLETED', 'CLOSED', 'CANCELLED')"));
        e.Property(x => x.WoNumber).HasColumnName("wo_number");
        e.Property(x => x.BomId).HasColumnName("bom_id");
        e.Property(x => x.FgSkuId).HasColumnName("fg_sku_id");
        e.Property(x => x.StoreId).HasColumnName("store_id");
        e.Property(x => x.QtyPlanned).HasColumnName("qty_planned").HasColumnType("numeric(18,4)");
        e.Property(x => x.QtyProduced).HasColumnName("qty_produced").HasColumnType("numeric(18,4)");
        e.Property(x => x.Status).HasColumnName("status");
        e.Property(x => x.PlannedStart).HasColumnName("planned_start");
        e.Property(x => x.PlannedEnd).HasColumnName("planned_end");
        e.Property(x => x.IdempotencyKey).HasColumnName("idempotency_key");
        e.HasOne<Bom>()
            .WithMany()
            .HasForeignKey(x => x.BomId)
            .OnDelete(DeleteBehavior.Restrict);
        e.HasIndex(x => x.WoNumber).IsUnique();
        e.HasIndex(x => x.IdempotencyKey).IsUnique();
        e.HasIndex(x => new { x.TenantId, x.Status });
        e.HasIndex(x => x.BomId);
        e.HasIndex(x => x.TenantId);
    }

    private void ConfigureRawMaterialIssue(EntityTypeBuilder<RawMaterialIssue> e)
    {
        ConfigureAuditable(e, "raw_material_issues");
        e.Property(x => x.WoId).HasColumnName("wo_id");
        e.Property(x => x.RawSkuId).HasColumnName("raw_sku_id");
        e.Property(x => x.QtyIssued).HasColumnName("qty_issued").HasColumnType("numeric(18,4)");
        e.Property(x => x.IssuedBy).HasColumnName("issued_by");
        e.HasOne<WorkOrder>()
            .WithMany()
            .HasForeignKey(x => x.WoId)
            .OnDelete(DeleteBehavior.Restrict);
        e.HasIndex(x => x.WoId);
        e.HasIndex(x => x.TenantId);
    }

    private void ConfigureProductionReceipt(EntityTypeBuilder<ProductionReceipt> e)
    {
        ConfigureAuditable(e, "production_receipts");
        e.Property(x => x.WoId).HasColumnName("wo_id");
        e.Property(x => x.FgSkuId).HasColumnName("fg_sku_id");
        e.Property(x => x.QtyReceived).HasColumnName("qty_received").HasColumnType("numeric(18,4)");
        e.Property(x => x.BatchId).HasColumnName("batch_id");
        e.HasOne<WorkOrder>()
            .WithMany()
            .HasForeignKey(x => x.WoId)
            .OnDelete(DeleteBehavior.Restrict);
        e.HasIndex(x => x.WoId);
        e.HasIndex(x => x.TenantId);
    }

    private void ConfigureQcInspection(EntityTypeBuilder<QcInspection> e)
    {
        ConfigureAuditable(e, "qc_inspections", tb => tb.HasCheckConstraint("CK_QcInspections_Result", "result IN ('PASS', 'FAIL', 'HOLD')"));
        e.Property(x => x.ReferenceType).HasColumnName("reference_type");
        e.Property(x => x.ReferenceId).HasColumnName("reference_id");
        e.Property(x => x.Inspector).HasColumnName("inspector");
        e.Property(x => x.Result).HasColumnName("result");
        e.Property(x => x.Remarks).HasColumnName("remarks");
        e.HasIndex(x => new { x.ReferenceType, x.ReferenceId });
        e.HasIndex(x => x.TenantId);
    }

    private void ConfigureByProduct(EntityTypeBuilder<ByProduct> e)
    {
        ConfigureAuditable(e, "by_products", tb => tb.HasCheckConstraint("CK_ByProducts_Disposal", "disposal IN ('RESTOCK', 'SCRAP', 'RETURN')"));
        e.Property(x => x.WoId).HasColumnName("wo_id");
        e.Property(x => x.SkuId).HasColumnName("sku_id");
        e.Property(x => x.Qty).HasColumnName("qty").HasColumnType("numeric(18,4)");
        e.Property(x => x.Disposal).HasColumnName("disposal");
        e.HasOne<WorkOrder>()
            .WithMany()
            .HasForeignKey(x => x.WoId)
            .OnDelete(DeleteBehavior.Restrict);
        e.HasIndex(x => x.WoId);
        e.HasIndex(x => x.TenantId);
    }

    private void ConfigureScrapRecord(EntityTypeBuilder<ScrapRecord> e)
    {
        ConfigureAuditable(e, "scrap_records");
        e.Property(x => x.WoId).HasColumnName("wo_id");
        e.Property(x => x.SkuId).HasColumnName("sku_id");
        e.Property(x => x.Qty).HasColumnName("qty").HasColumnType("numeric(18,4)");
        e.Property(x => x.ReasonCode).HasColumnName("reason_code");
        e.HasOne<WorkOrder>()
            .WithMany()
            .HasForeignKey(x => x.WoId)
            .OnDelete(DeleteBehavior.Restrict);
        e.HasIndex(x => x.WoId);
        e.HasIndex(x => x.TenantId);
    }

    private void ConfigureSubcontractor(EntityTypeBuilder<Subcontractor> e)
    {
        ConfigureAuditable(e, "subcontractors", tb => tb.HasCheckConstraint("CK_Subcontractors_Status", "status IN ('ACTIVE', 'INACTIVE')"));
        e.Property(x => x.SupplierId).HasColumnName("supplier_id");
        e.Property(x => x.Capability).HasColumnName("capability");
        e.Property(x => x.Status).HasColumnName("status");
        e.HasIndex(x => new { x.TenantId, x.SupplierId }).IsUnique();
        e.HasIndex(x => x.SupplierId);
        e.HasIndex(x => x.TenantId);
    }

    private void ConfigureSubcontractOrder(EntityTypeBuilder<SubcontractOrder> e)
    {
        ConfigureAuditable(e, "subcontract_orders", tb => tb.HasCheckConstraint("CK_SubcontractOrders_Status", "status IN ('DRAFT', 'SENT', 'RECEIVED', 'CLOSED', 'CANCELLED')"));
        e.Property(x => x.SubcontractorId).HasColumnName("subcontractor_id");
        e.Property(x => x.WoId).HasColumnName("wo_id");
        e.Property(x => x.Qty).HasColumnName("qty").HasColumnType("numeric(18,4)");
        e.Property(x => x.Status).HasColumnName("status");
        e.HasOne<Subcontractor>()
            .WithMany()
            .HasForeignKey(x => x.SubcontractorId)
            .OnDelete(DeleteBehavior.Restrict);
        e.HasOne<WorkOrder>()
            .WithMany()
            .HasForeignKey(x => x.WoId)
            .OnDelete(DeleteBehavior.Restrict);
        e.HasIndex(x => x.SubcontractorId);
        e.HasIndex(x => x.WoId);
        e.HasIndex(x => x.TenantId);
    }

    private void ConfigureProductionCost(EntityTypeBuilder<ProductionCost> e)
    {
        ConfigureAuditable(e, "production_costs");
        e.Property(x => x.WoId).HasColumnName("wo_id");
        e.Property(x => x.MaterialCost).HasColumnName("material_cost").HasColumnType("numeric(18,2)");
        e.Property(x => x.LabourCost).HasColumnName("labour_cost").HasColumnType("numeric(18,2)");
        e.Property(x => x.OverheadCost).HasColumnName("overhead_cost").HasColumnType("numeric(18,2)");
        e.Property(x => x.TotalCost).HasColumnName("total_cost").HasColumnType("numeric(18,2)");
        e.Property(x => x.CostingBasis).HasColumnName("costing_basis");
        e.HasOne<WorkOrder>()
            .WithMany()
            .HasForeignKey(x => x.WoId)
            .OnDelete(DeleteBehavior.Restrict);
        e.HasIndex(x => x.WoId).IsUnique();
        e.HasIndex(x => x.TenantId);
    }

    private void ConfigureOutbox(EntityTypeBuilder<OutboxEvent> e)
    {
        e.ToTable("outbox_events", "production", tb => tb.HasCheckConstraint("CK_OutboxEvents_Status", "status IN ('PENDING', 'PUBLISHED', 'FAILED')"));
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
        // Mirrors 05_production.sql: inbox CHECK ('RECEIVED', 'PROCESSED',
        // 'FAILED'), default 'RECEIVED' — the same as Identity/Catalog/
        // Procurement and the Shared Kernel InboxEvent default. (Fixed
        // 2026-12-04: the SQL originally said PENDING here and in 04/06–07/
        // 12–16; aligned to RECEIVED at source because the kernel default
        // would have failed those CHECKs the moment a consumer wrote an
        // inbox row.)
        e.ToTable("inbox_events", "production", tb => tb.HasCheckConstraint("CK_InboxEvents_Status", "status IN ('RECEIVED', 'PROCESSED', 'FAILED')"));
        e.HasKey(x => x.EventId);
        e.Property(x => x.EventId).HasColumnName("event_id");
        e.Property(x => x.TenantId).HasColumnName("tenant_id");
        e.Property(x => x.ReceivedAt).HasColumnName("received_at");
        e.Property(x => x.ProcessedAt).HasColumnName("processed_at");
        e.Property(x => x.Status).HasColumnName("status");
        e.HasQueryFilter(x => x.TenantId == _tenantProvider.TenantId);
        e.HasIndex(x => x.Status);
    }

    // Slice 13 Production completion (sql/05 Slice 13 block).
    private void ConfigureSlice13(ModelBuilder modelBuilder)
    {
        var routing = modelBuilder.Entity<RoutingOperation>();
        ConfigureAuditable(routing, "routing_operations", tb =>
            tb.HasCheckConstraint("CK_RoutingOperations_Status",
                "status IN ('PENDING', 'IN_PROGRESS', 'COMPLETED', 'SKIPPED')"));
        routing.Property(x => x.WorkOrderId).HasColumnName("work_order_id");
        routing.Property(x => x.Sequence).HasColumnName("sequence");
        routing.Property(x => x.WorkCentreId).HasColumnName("work_centre_id");
        routing.Property(x => x.OperationName).HasColumnName("operation_name");
        routing.Property(x => x.StandardMinutesPerUnit).HasColumnName("standard_minutes_per_unit").HasColumnType("numeric(18,4)");
        routing.Property(x => x.QtyCompleted).HasColumnName("qty_completed").HasColumnType("numeric(18,4)");
        routing.Property(x => x.QtyScrapped).HasColumnName("qty_scrapped").HasColumnType("numeric(18,4)");
        routing.Property(x => x.Status).HasColumnName("status");
        routing.HasIndex(x => new { x.TenantId, x.WorkOrderId, x.Sequence });

        var leg = modelBuilder.Entity<SubcontractLeg>();
        ConfigureAuditable(leg, "subcontract_legs");
        leg.Property(x => x.SubcontractOrderId).HasColumnName("subcontract_order_id");
        leg.Property(x => x.LegKind).HasColumnName("leg_kind");
        leg.Property(x => x.SkuId).HasColumnName("sku_id");
        leg.Property(x => x.StoreId).HasColumnName("store_id");
        leg.Property(x => x.Qty).HasColumnName("qty").HasColumnType("numeric(18,4)");
        leg.Property(x => x.ChallanNumber).HasColumnName("challan_number");
        leg.Property(x => x.JobWorkCharge).HasColumnName("job_work_charge").HasColumnType("numeric(18,2)");
        leg.Property(x => x.GstRatePct).HasColumnName("gst_rate_pct").HasColumnType("numeric(5,2)");
        leg.HasIndex(x => new { x.TenantId, x.SubcontractOrderId });

        var actual = modelBuilder.Entity<ProductionActual>();
        ConfigureAuditable(actual, "production_actuals");
        actual.Property(x => x.WorkOrderId).HasColumnName("work_order_id");
        actual.Property(x => x.FgSkuId).HasColumnName("fg_sku_id");
        actual.Property(x => x.Period).HasColumnName("period");
        actual.Property(x => x.QtyProduced).HasColumnName("qty_produced").HasColumnType("numeric(18,4)");
        actual.Property(x => x.QtyScrapped).HasColumnName("qty_scrapped").HasColumnType("numeric(18,4)");
        actual.Property(x => x.SourceDocumentKey).HasColumnName("source_document_key");
        actual.HasIndex(x => new { x.TenantId, x.SourceDocumentKey }).IsUnique();
    }
}
