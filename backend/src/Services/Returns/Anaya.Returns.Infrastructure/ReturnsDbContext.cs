using Anaya.Returns.Application;
using Anaya.Returns.Application.Repositories;
using Anaya.Returns.Domain;
using Anaya.Shared.Kernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Anaya.Returns.Infrastructure;

/// <summary>
/// Maps to the existing tables created by sql/10_returns.sql. The schema is managed
/// by those SQL files (Babi runs them); this context NEVER calls EnsureCreated or
/// Migrate, and there are no EF migrations in this service.
///
/// Cross-service references (pos.sales, orders.orders, identity.stores,
/// customer.customers, catalog.skus) are plain uuid columns with no FK. The
/// in-service FKs are returns ← return_lines / inspections / refunds / exchanges.
///
/// Every entity uses ConfigureAuditable — all five domain tables carry the
/// audit columns (created_at, updated_at, created_by, updated_by, version).
/// No table has a database-generated column.
/// </summary>
public sealed class ReturnsDbContext : DbContext, IReturnsDbContext, IUnitOfWork
{
    private readonly ITenantProvider _tenantProvider;

    public ReturnsDbContext(DbContextOptions<ReturnsDbContext> options, ITenantProvider tenantProvider)
        : base(options)
    {
        _tenantProvider = tenantProvider;
    }

    public DbSet<Return> Returns => Set<Return>();
    public DbSet<ReturnLine> ReturnLines => Set<ReturnLine>();
    public DbSet<Inspection> Inspections => Set<Inspection>();
    public DbSet<Refund> Refunds => Set<Refund>();
    public DbSet<Exchange> Exchanges => Set<Exchange>();
    public DbSet<OutboxEvent> OutboxEvents => Set<OutboxEvent>();
    public DbSet<InboxEvent> InboxEvents => Set<InboxEvent>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ConfigureReturn(modelBuilder.Entity<Return>());
        ConfigureReturnLine(modelBuilder.Entity<ReturnLine>());
        ConfigureInspection(modelBuilder.Entity<Inspection>());
        ConfigureRefund(modelBuilder.Entity<Refund>());
        ConfigureExchange(modelBuilder.Entity<Exchange>());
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
        entity.ToTable(table, "returns", tb => tableConfig?.Invoke(tb));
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

    private void ConfigureReturn(EntityTypeBuilder<Return> e)
    {
        ConfigureAuditable(e, "returns", tb =>
        {
            tb.HasCheckConstraint("CK_Returns_Status", "status IN ('RECEIVED', 'UNDER_INSPECTION', 'RESTOCKED', 'EXCHANGED', 'REFUNDED', 'DISPOSED', 'CLOSED', 'CANCELLED')");
            tb.HasCheckConstraint("CK_Returns_SourceType", "source_type IN ('POS_SALE', 'ORDER')");
        });
        e.Property(x => x.ReturnNumber).HasColumnName("return_number");
        e.Property(x => x.SourceType).HasColumnName("source_type");
        e.Property(x => x.SourceId).HasColumnName("source_id");
        e.Property(x => x.StoreId).HasColumnName("store_id");
        e.Property(x => x.CustomerId).HasColumnName("customer_id");
        e.Property(x => x.CustomerPhone).HasColumnName("customer_phone");
        e.Property(x => x.Status).HasColumnName("status");
        e.Property(x => x.ReasonCode).HasColumnName("reason_code");
        e.Property(x => x.ReturnDate).HasColumnName("return_date");
        e.Property(x => x.IdempotencyKey).HasColumnName("idempotency_key");
        e.HasIndex(x => x.ReturnNumber).IsUnique();
        e.HasIndex(x => x.IdempotencyKey).IsUnique();
        e.HasIndex(x => x.TenantId);
        e.HasIndex(x => new { x.SourceType, x.SourceId });
        e.HasIndex(x => x.CustomerId);
        e.HasIndex(x => x.Status);
    }

    private void ConfigureReturnLine(EntityTypeBuilder<ReturnLine> e)
    {
        ConfigureAuditable(e, "return_lines", tb => tb.HasCheckConstraint("CK_ReturnLines_Condition", "condition IN ('GOOD', 'DAMAGED', 'EXPIRED')"));
        e.Property(x => x.ReturnId).HasColumnName("return_id");
        e.Property(x => x.SkuId).HasColumnName("sku_id");
        e.Property(x => x.QtyReturned).HasColumnName("qty_returned").HasColumnType("numeric(18,4)");
        e.Property(x => x.QtyRestocked).HasColumnName("qty_restocked").HasColumnType("numeric(18,4)");
        e.Property(x => x.QtyDisposed).HasColumnName("qty_disposed").HasColumnType("numeric(18,4)");
        // Stored ReturnedValue snapshot (D-A9, 2026-12-19): the refund cap.
        e.Property(x => x.ReturnedValue).HasColumnName("returned_value").HasColumnType("numeric(18,2)");
        e.Property(x => x.TaxAmount).HasColumnName("tax_amount").HasColumnType("numeric(18,2)");
        e.Property(x => x.CgstAmount).HasColumnName("cgst_amount").HasColumnType("numeric(18,2)");
        e.Property(x => x.SgstAmount).HasColumnName("sgst_amount").HasColumnType("numeric(18,2)");
        e.Property(x => x.IgstAmount).HasColumnName("igst_amount").HasColumnType("numeric(18,2)");
        e.Property(x => x.CessAmount).HasColumnName("cess_amount").HasColumnType("numeric(18,2)");
        e.Property(x => x.Condition).HasColumnName("condition");
        e.HasOne<Return>()
            .WithMany()
            .HasForeignKey(x => x.ReturnId)
            .OnDelete(DeleteBehavior.Restrict);
        e.HasIndex(x => x.TenantId);
        e.HasIndex(x => x.ReturnId);
        e.HasIndex(x => x.SkuId);
    }

    private void ConfigureInspection(EntityTypeBuilder<Inspection> e)
    {
        ConfigureAuditable(e, "inspections", tb => tb.HasCheckConstraint("CK_Inspections_Result", "result IN ('RESTOCK', 'REFURBISH', 'DISPOSE')"));
        e.Property(x => x.ReturnId).HasColumnName("return_id");
        e.Property(x => x.Inspector).HasColumnName("inspector");
        e.Property(x => x.Result).HasColumnName("result");
        e.Property(x => x.Remarks).HasColumnName("remarks");
        e.HasOne<Return>()
            .WithMany()
            .HasForeignKey(x => x.ReturnId)
            .OnDelete(DeleteBehavior.Restrict);
        e.HasIndex(x => x.TenantId);
        e.HasIndex(x => x.ReturnId);
    }

    private void ConfigureRefund(EntityTypeBuilder<Refund> e)
    {
        ConfigureAuditable(e, "refunds", tb =>
        {
            tb.HasCheckConstraint("CK_Refunds_Method", "method IN ('CASH', 'UPI', 'CARD', 'BANK', 'UDHAAR', 'POINTS')");
            tb.HasCheckConstraint("CK_Refunds_Status", "status IN ('PENDING', 'APPROVED', 'PROCESSED', 'FAILED')");
        });
        e.Property(x => x.ReturnId).HasColumnName("return_id");
        e.Property(x => x.Amount).HasColumnName("amount").HasColumnType("numeric(18,2)");
        e.Property(x => x.Method).HasColumnName("method");
        e.Property(x => x.Status).HasColumnName("status");
        e.Property(x => x.ProcessedAt).HasColumnName("processed_at");
        e.HasOne<Return>()
            .WithMany()
            .HasForeignKey(x => x.ReturnId)
            .OnDelete(DeleteBehavior.Restrict);
        e.HasIndex(x => x.TenantId);
        e.HasIndex(x => x.ReturnId);
        e.HasIndex(x => x.Status);
    }

    private void ConfigureExchange(EntityTypeBuilder<Exchange> e)
    {
        ConfigureAuditable(e, "exchanges");
        e.Property(x => x.ReturnId).HasColumnName("return_id");
        e.Property(x => x.NewSkuId).HasColumnName("new_sku_id");
        e.Property(x => x.Qty).HasColumnName("qty").HasColumnType("numeric(18,4)");
        e.Property(x => x.PriceDifference).HasColumnName("price_difference").HasColumnType("numeric(18,2)");
        e.HasOne<Return>()
            .WithMany()
            .HasForeignKey(x => x.ReturnId)
            .OnDelete(DeleteBehavior.Restrict);
        e.HasIndex(x => x.TenantId);
        e.HasIndex(x => x.ReturnId);
    }

    private void ConfigureOutbox(EntityTypeBuilder<OutboxEvent> e)
    {
        e.ToTable("outbox_events", "returns", tb => tb.HasCheckConstraint("CK_OutboxEvents_Status", "status IN ('PENDING', 'PUBLISHED', 'FAILED')"));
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
        // Mirrors 10_returns.sql: inbox CHECK ('RECEIVED', 'PROCESSED',
        // 'FAILED'), default 'RECEIVED' — the same as Identity/Catalog/
        // Procurement/Production/Inventory/Warehouse/Pos/Orders and the Shared
        // Kernel InboxEvent default.
        e.ToTable("inbox_events", "returns", tb => tb.HasCheckConstraint("CK_InboxEvents_Status", "status IN ('RECEIVED', 'PROCESSED', 'FAILED')"));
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
