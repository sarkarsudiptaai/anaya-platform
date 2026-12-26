using Anaya.Shared.Kernel;
using Anaya.Warehouse.Application;
using Anaya.Warehouse.Application.Repositories;
using Anaya.Warehouse.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Anaya.Warehouse.Infrastructure;

/// <summary>
/// Maps to the existing tables created by sql/07_warehouse.sql. The schema is managed
/// by those SQL files (Babi runs them); this context NEVER calls EnsureCreated or
/// Migrate, and there are no EF migrations in this service.
///
/// Cross-service references (identity.stores, procurement.goods_receipts,
/// catalog.skus, sales.orders) are plain uuid columns with no FK. The in-service
/// FKs are warehouses ← storage_locations / putaways / picks, putaways ←
/// putaway_lines, storage_locations ← putaway_lines / pick_lines, picks ←
/// pick_lines, stock_transfers ← stock_transfer_lines.
///
/// Every entity uses ConfigureAuditable — all eight tables carry the standard
/// audit columns and no table has a database-generated column.
/// </summary>
public sealed class WarehouseDbContext : DbContext, IWarehouseDbContext, IUnitOfWork
{
    private readonly ITenantProvider _tenantProvider;

    public WarehouseDbContext(DbContextOptions<WarehouseDbContext> options, ITenantProvider tenantProvider)
        : base(options)
    {
        _tenantProvider = tenantProvider;
    }

    public DbSet<Domain.Warehouse> Warehouses => Set<Domain.Warehouse>();
    public DbSet<StorageLocation> StorageLocations => Set<StorageLocation>();
    public DbSet<Putaway> Putaways => Set<Putaway>();
    public DbSet<PutawayLine> PutawayLines => Set<PutawayLine>();
    public DbSet<Pick> Picks => Set<Pick>();
    public DbSet<PickLine> PickLines => Set<PickLine>();
    public DbSet<StockTransfer> StockTransfers => Set<StockTransfer>();
    public DbSet<StockTransferLine> StockTransferLines => Set<StockTransferLine>();
    public DbSet<LocationBalance> LocationBalances => Set<LocationBalance>();
    public DbSet<ShortPickException> ShortPickExceptions => Set<ShortPickException>();
    public DbSet<OutboxEvent> OutboxEvents => Set<OutboxEvent>();
    public DbSet<InboxEvent> InboxEvents => Set<InboxEvent>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ConfigureWarehouse(modelBuilder.Entity<Domain.Warehouse>());
        ConfigureStorageLocation(modelBuilder.Entity<StorageLocation>());
        ConfigurePutaway(modelBuilder.Entity<Putaway>());
        ConfigurePutawayLine(modelBuilder.Entity<PutawayLine>());
        ConfigurePick(modelBuilder.Entity<Pick>());
        ConfigurePickLine(modelBuilder.Entity<PickLine>());
        ConfigureStockTransfer(modelBuilder.Entity<StockTransfer>());
        ConfigureStockTransferLine(modelBuilder.Entity<StockTransferLine>());
        ConfigureLocationBalance(modelBuilder.Entity<LocationBalance>());
        ConfigureShortPickException(modelBuilder.Entity<ShortPickException>());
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
        entity.ToTable(table, "warehouse", tb => tableConfig?.Invoke(tb));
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

    private void ConfigureWarehouse(EntityTypeBuilder<Domain.Warehouse> e)
    {
        ConfigureAuditable(e, "warehouses");
        e.Property(x => x.Code).HasColumnName("code");
        e.Property(x => x.Name).HasColumnName("name");
        e.Property(x => x.StoreId).HasColumnName("store_id");
        e.Property(x => x.Address).HasColumnName("address");
        e.HasIndex(x => new { x.TenantId, x.Code }).IsUnique();
        e.HasIndex(x => x.TenantId);
    }

    private void ConfigureStorageLocation(EntityTypeBuilder<StorageLocation> e)
    {
        ConfigureAuditable(e, "storage_locations");
        e.Property(x => x.WarehouseId).HasColumnName("warehouse_id");
        e.Property(x => x.Code).HasColumnName("code");
        e.Property(x => x.Zone).HasColumnName("zone");
        e.Property(x => x.Capacity).HasColumnName("capacity").HasColumnType("numeric(18,4)");
        e.Property(x => x.ParentLocationId).HasColumnName("parent_location_id");
        e.Property(x => x.Kind).HasColumnName("kind").HasDefaultValue("BIN");
        e.HasIndex(x => x.ParentLocationId);
        e.HasOne<Domain.Warehouse>()
            .WithMany()
            .HasForeignKey(x => x.WarehouseId)
            .OnDelete(DeleteBehavior.Restrict);
        e.HasIndex(x => new { x.TenantId, x.WarehouseId, x.Code }).IsUnique();
        e.HasIndex(x => x.TenantId);
        e.HasIndex(x => x.WarehouseId);
    }

    private void ConfigurePutaway(EntityTypeBuilder<Putaway> e)
    {
        ConfigureAuditable(e, "putaways", tb => tb.HasCheckConstraint("CK_Putaways_Status", "status IN ('DRAFT', 'IN_PROGRESS', 'COMPLETED')"));
        e.Property(x => x.GrnId).HasColumnName("grn_id");
        e.Property(x => x.WarehouseId).HasColumnName("warehouse_id");
        e.Property(x => x.Status).HasColumnName("status");
        e.Property(x => x.PutawayDate).HasColumnName("putaway_date").HasColumnType("date");
        e.HasOne<Domain.Warehouse>()
            .WithMany()
            .HasForeignKey(x => x.WarehouseId)
            .OnDelete(DeleteBehavior.Restrict);
        e.HasIndex(x => x.TenantId);
        e.HasIndex(x => x.WarehouseId);
        e.HasIndex(x => x.GrnId);
        e.HasIndex(x => new { x.TenantId, x.Status });
    }

    private void ConfigurePutawayLine(EntityTypeBuilder<PutawayLine> e)
    {
        ConfigureAuditable(e, "putaway_lines");
        e.Property(x => x.PutawayId).HasColumnName("putaway_id");
        e.Property(x => x.SkuId).HasColumnName("sku_id");
        e.Property(x => x.LocationId).HasColumnName("location_id");
        e.Property(x => x.Qty).HasColumnName("qty").HasColumnType("numeric(18,4)");
        e.HasOne<Putaway>()
            .WithMany()
            .HasForeignKey(x => x.PutawayId)
            .OnDelete(DeleteBehavior.Restrict);
        e.HasOne<StorageLocation>()
            .WithMany()
            .HasForeignKey(x => x.LocationId)
            .OnDelete(DeleteBehavior.Restrict);
        e.HasIndex(x => x.TenantId);
        e.HasIndex(x => x.PutawayId);
        e.HasIndex(x => x.LocationId);
    }

    private void ConfigurePick(EntityTypeBuilder<Pick> e)
    {
        ConfigureAuditable(e, "picks", tb => tb.HasCheckConstraint("CK_Picks_Status", "status IN ('DRAFT', 'IN_PROGRESS', 'COMPLETED', 'CANCELLED')"));
        e.Property(x => x.OrderId).HasColumnName("order_id");
        e.Property(x => x.WarehouseId).HasColumnName("warehouse_id");
        e.Property(x => x.Status).HasColumnName("status");
        e.Property(x => x.Picker).HasColumnName("picker");
        e.HasOne<Domain.Warehouse>()
            .WithMany()
            .HasForeignKey(x => x.WarehouseId)
            .OnDelete(DeleteBehavior.Restrict);
        e.HasIndex(x => x.TenantId);
        e.HasIndex(x => x.WarehouseId);
        e.HasIndex(x => x.OrderId);
        e.HasIndex(x => new { x.TenantId, x.Status });
    }

    private void ConfigurePickLine(EntityTypeBuilder<PickLine> e)
    {
        ConfigureAuditable(e, "pick_lines");
        e.Property(x => x.PickId).HasColumnName("pick_id");
        e.Property(x => x.SkuId).HasColumnName("sku_id");
        e.Property(x => x.LocationId).HasColumnName("location_id");
        e.Property(x => x.QtyPicked).HasColumnName("qty_picked").HasColumnType("numeric(18,4)");
        e.Property(x => x.QtyOrdered).HasColumnName("qty_ordered").HasColumnType("numeric(18,4)");
        e.Property(x => x.CartonCode).HasColumnName("carton_code");
        e.HasOne<Pick>()
            .WithMany()
            .HasForeignKey(x => x.PickId)
            .OnDelete(DeleteBehavior.Restrict);
        e.HasOne<StorageLocation>()
            .WithMany()
            .HasForeignKey(x => x.LocationId)
            .OnDelete(DeleteBehavior.Restrict);
        e.HasIndex(x => x.TenantId);
        e.HasIndex(x => x.PickId);
        e.HasIndex(x => x.LocationId);
    }

    private void ConfigureStockTransfer(EntityTypeBuilder<StockTransfer> e)
    {
        ConfigureAuditable(e, "stock_transfers", tb => tb.HasCheckConstraint("CK_StockTransfers_Status", "status IN ('DRAFT', 'IN_TRANSIT', 'RECEIVED', 'CANCELLED')"));
        e.Property(x => x.TransferNumber).HasColumnName("transfer_number");
        e.Property(x => x.FromStoreId).HasColumnName("from_store_id");
        e.Property(x => x.ToStoreId).HasColumnName("to_store_id");
        e.Property(x => x.Status).HasColumnName("status");
        e.Property(x => x.IdempotencyKey).HasColumnName("idempotency_key");
        e.HasIndex(x => x.TransferNumber).IsUnique();
        e.HasIndex(x => x.IdempotencyKey).IsUnique();
        e.HasIndex(x => x.TenantId);
        e.HasIndex(x => new { x.TenantId, x.Status });
    }

    private void ConfigureStockTransferLine(EntityTypeBuilder<StockTransferLine> e)
    {
        ConfigureAuditable(e, "stock_transfer_lines");
        e.Property(x => x.TransferId).HasColumnName("transfer_id");
        e.Property(x => x.SkuId).HasColumnName("sku_id");
        e.Property(x => x.Qty).HasColumnName("qty").HasColumnType("numeric(18,4)");
        e.Property(x => x.QtyReceived).HasColumnName("qty_received").HasColumnType("numeric(18,4)");
        e.HasOne<StockTransfer>()
            .WithMany()
            .HasForeignKey(x => x.TransferId)
            .OnDelete(DeleteBehavior.Restrict);
        e.HasIndex(x => x.TenantId);
        e.HasIndex(x => x.TransferId);
        e.HasIndex(x => x.SkuId);
    }

    private void ConfigureLocationBalance(EntityTypeBuilder<LocationBalance> e)
    {
        ConfigureAuditable(e, "location_balances", tb =>
            tb.HasCheckConstraint("CK_LocationBalances_Qty", "qty >= 0"));
        e.Property(x => x.WarehouseId).HasColumnName("warehouse_id");
        e.Property(x => x.LocationId).HasColumnName("location_id");
        e.Property(x => x.SkuId).HasColumnName("sku_id");
        e.Property(x => x.Qty).HasColumnName("qty").HasColumnType("numeric(18,4)");
        e.HasIndex(x => new { x.TenantId, x.WarehouseId, x.LocationId, x.SkuId }).IsUnique();
    }
    private void ConfigureShortPickException(EntityTypeBuilder<ShortPickException> e)
    {
        ConfigureAuditable(e, "short_pick_exceptions", tb =>
            tb.HasCheckConstraint("CK_ShortPickExceptions_Status", "status IN ('OPEN', 'RESOLVED')"));
        e.Property(x => x.PickId).HasColumnName("pick_id");
        e.Property(x => x.SkuId).HasColumnName("sku_id");
        e.Property(x => x.LocationId).HasColumnName("location_id");
        e.Property(x => x.QtyOrdered).HasColumnName("qty_ordered").HasColumnType("numeric(18,4)");
        e.Property(x => x.QtyPicked).HasColumnName("qty_picked").HasColumnType("numeric(18,4)");
        e.Ignore(x => x.ShortQty);
        e.Property(x => x.Status).HasColumnName("status");
        e.Property(x => x.Resolution).HasColumnName("resolution");
        e.HasIndex(x => new { x.TenantId, x.Status });
    }
    private void ConfigureOutbox(EntityTypeBuilder<OutboxEvent> e)
    {
        e.ToTable("outbox_events", "warehouse", tb => tb.HasCheckConstraint("CK_OutboxEvents_Status", "status IN ('PENDING', 'PUBLISHED', 'FAILED')"));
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
        // Mirrors 07_warehouse.sql: inbox CHECK ('RECEIVED', 'PROCESSED',
        // 'FAILED'), default 'RECEIVED' — the same as Identity/Catalog/
        // Procurement/Production/Inventory and the Shared Kernel InboxEvent default.
        e.ToTable("inbox_events", "warehouse", tb => tb.HasCheckConstraint("CK_InboxEvents_Status", "status IN ('RECEIVED', 'PROCESSED', 'FAILED')"));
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
