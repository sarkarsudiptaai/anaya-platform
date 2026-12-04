using Anaya.Orders.Application;
using Anaya.Orders.Application.Repositories;
using Anaya.Orders.Domain;
using Anaya.Shared.Kernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Anaya.Orders.Infrastructure;

/// <summary>
/// Maps to the existing tables created by sql/09_orders.sql. The schema is managed
/// by those SQL files (Babi runs them); this context NEVER calls EnsureCreated or
/// Migrate, and there are no EF migrations in this service.
///
/// Cross-service references (customer.customers, master.organisation store,
/// catalog.skus, warehouse.warehouses) are plain uuid columns with no FK. The
/// in-service FKs are channels ← orders, b2b_customers ← orders / credit_checks,
/// orders ← order_lines / credit_checks / fulfilments, order_lines ←
/// fulfilment_lines, fulfilments ← fulfilment_lines / deliveries.
///
/// Every entity uses ConfigureAuditable except FulfilmentLine, which is a
/// junction row (IHasTenant + IHasCreatedAt only — the table has no updated_at /
/// version columns) and is mapped with ConfigureAppendOnly instead. No table has
/// a database-generated column.
/// </summary>
public sealed class OrdersDbContext : DbContext, IOrdersDbContext, IUnitOfWork
{
    private readonly ITenantProvider _tenantProvider;

    public OrdersDbContext(DbContextOptions<OrdersDbContext> options, ITenantProvider tenantProvider)
        : base(options)
    {
        _tenantProvider = tenantProvider;
    }

    public DbSet<Channel> Channels => Set<Channel>();
    public DbSet<B2bCustomer> B2bCustomers => Set<B2bCustomer>();
    public DbSet<Order> Orders => Set<Order>();
    public DbSet<OrderLine> OrderLines => Set<OrderLine>();
    public DbSet<CreditCheck> CreditChecks => Set<CreditCheck>();
    public DbSet<Fulfilment> Fulfilments => Set<Fulfilment>();
    public DbSet<FulfilmentLine> FulfilmentLines => Set<FulfilmentLine>();
    public DbSet<Delivery> Deliveries => Set<Delivery>();
    public DbSet<OutboxEvent> OutboxEvents => Set<OutboxEvent>();
    public DbSet<InboxEvent> InboxEvents => Set<InboxEvent>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ConfigureChannel(modelBuilder.Entity<Channel>());
        ConfigureB2bCustomer(modelBuilder.Entity<B2bCustomer>());
        ConfigureOrder(modelBuilder.Entity<Order>());
        ConfigureOrderLine(modelBuilder.Entity<OrderLine>());
        ConfigureCreditCheck(modelBuilder.Entity<CreditCheck>());
        ConfigureFulfilment(modelBuilder.Entity<Fulfilment>());
        ConfigureFulfilmentLine(modelBuilder.Entity<FulfilmentLine>());
        ConfigureDelivery(modelBuilder.Entity<Delivery>());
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
        entity.ToTable(table, "orders", tb => tableConfig?.Invoke(tb));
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
    {
        entity.ToTable(table, "orders");
        entity.HasKey("Id");
        entity.Property<Guid>("Id").HasColumnName("id").HasDefaultValueSql("gen_random_uuid()");
        entity.Property(e => e.TenantId).HasColumnName("tenant_id");
        entity.Property(e => e.CreatedAt).HasColumnName("created_at");
        entity.HasQueryFilter(e => e.TenantId == _tenantProvider.TenantId);
    }

    private void ConfigureChannel(EntityTypeBuilder<Channel> e)
    {
        ConfigureAuditable(e, "channels");
        e.Property(x => x.Code).HasColumnName("code");
        e.Property(x => x.Name).HasColumnName("name");
        // DDL: code is UNIQUE on its own (not per tenant).
        e.HasIndex(x => x.Code).IsUnique();
        e.HasIndex(x => x.TenantId);
    }

    private void ConfigureB2bCustomer(EntityTypeBuilder<B2bCustomer> e)
    {
        ConfigureAuditable(e, "b2b_customers", tb => tb.HasCheckConstraint("CK_B2bCustomers_Status", "status IN ('ACTIVE', 'BLOCKED', 'INACTIVE')"));
        e.Property(x => x.Code).HasColumnName("code");
        e.Property(x => x.LegalName).HasColumnName("legal_name");
        e.Property(x => x.Gstin).HasColumnName("gstin");
        e.Property(x => x.CreditLimit).HasColumnName("credit_limit").HasColumnType("numeric(18,2)");
        e.Property(x => x.CreditUsed).HasColumnName("credit_used").HasColumnType("numeric(18,2)");
        e.Property(x => x.PaymentTerms).HasColumnName("payment_terms");
        e.Property(x => x.Status).HasColumnName("status");
        e.HasIndex(x => new { x.TenantId, x.Code }).IsUnique();
        e.HasIndex(x => x.TenantId);
        e.HasIndex(x => x.Status);
    }

    private void ConfigureOrder(EntityTypeBuilder<Order> e)
    {
        ConfigureAuditable(e, "orders", tb => tb.HasCheckConstraint("CK_Orders_Status", "status IN ('DRAFT', 'CONFIRMED', 'ALLOCATED', 'PICKED', 'PACKED', 'DISPATCHED', 'DELIVERED', 'CLOSED', 'CANCELLED')"));
        e.Property(x => x.OrderNumber).HasColumnName("order_number");
        e.Property(x => x.ChannelId).HasColumnName("channel_id");
        e.Property(x => x.B2bCustomerId).HasColumnName("b2b_customer_id");
        e.Property(x => x.CustomerId).HasColumnName("customer_id");
        e.Property(x => x.StoreId).HasColumnName("store_id");
        e.Property(x => x.Status).HasColumnName("status");
        e.Property(x => x.OrderDate).HasColumnName("order_date");
        e.Property(x => x.TotalAmount).HasColumnName("total_amount").HasColumnType("numeric(18,2)");
        e.Property(x => x.IdempotencyKey).HasColumnName("idempotency_key");
        e.HasOne<Channel>()
            .WithMany()
            .HasForeignKey(x => x.ChannelId)
            .OnDelete(DeleteBehavior.Restrict);
        e.HasOne<B2bCustomer>()
            .WithMany()
            .HasForeignKey(x => x.B2bCustomerId)
            .OnDelete(DeleteBehavior.Restrict);
        e.HasIndex(x => x.OrderNumber).IsUnique();
        e.HasIndex(x => x.IdempotencyKey).IsUnique();
        e.HasIndex(x => x.TenantId);
        e.HasIndex(x => x.ChannelId);
        e.HasIndex(x => x.B2bCustomerId);
        e.HasIndex(x => x.CustomerId);
        e.HasIndex(x => x.Status);
    }

    private void ConfigureOrderLine(EntityTypeBuilder<OrderLine> e)
    {
        ConfigureAuditable(e, "order_lines");
        e.Property(x => x.OrderId).HasColumnName("order_id");
        e.Property(x => x.SkuId).HasColumnName("sku_id");
        e.Property(x => x.QtyOrdered).HasColumnName("qty_ordered").HasColumnType("numeric(18,4)");
        e.Property(x => x.QtyAllocated).HasColumnName("qty_allocated").HasColumnType("numeric(18,4)");
        e.Property(x => x.QtyFulfilled).HasColumnName("qty_fulfilled").HasColumnType("numeric(18,4)");
        e.Property(x => x.UnitPrice).HasColumnName("unit_price").HasColumnType("numeric(18,2)");
        e.Property(x => x.LineTotal).HasColumnName("line_total").HasColumnType("numeric(18,2)");
        e.HasOne<Order>()
            .WithMany()
            .HasForeignKey(x => x.OrderId)
            .OnDelete(DeleteBehavior.Restrict);
        e.HasIndex(x => x.TenantId);
        e.HasIndex(x => x.OrderId);
        e.HasIndex(x => x.SkuId);
    }

    private void ConfigureCreditCheck(EntityTypeBuilder<CreditCheck> e)
    {
        ConfigureAuditable(e, "credit_checks", tb => tb.HasCheckConstraint("CK_CreditChecks_Result", "result IN ('APPROVED', 'BLOCKED')"));
        e.Property(x => x.B2bCustomerId).HasColumnName("b2b_customer_id");
        e.Property(x => x.OrderId).HasColumnName("order_id");
        e.Property(x => x.RequestedAmount).HasColumnName("requested_amount").HasColumnType("numeric(18,2)");
        e.Property(x => x.Result).HasColumnName("result");
        e.Property(x => x.CheckedAt).HasColumnName("checked_at");
        e.HasOne<B2bCustomer>()
            .WithMany()
            .HasForeignKey(x => x.B2bCustomerId)
            .OnDelete(DeleteBehavior.Restrict);
        e.HasOne<Order>()
            .WithMany()
            .HasForeignKey(x => x.OrderId)
            .OnDelete(DeleteBehavior.Restrict);
        e.HasIndex(x => x.TenantId);
        e.HasIndex(x => x.B2bCustomerId);
        e.HasIndex(x => x.OrderId);
    }

    private void ConfigureFulfilment(EntityTypeBuilder<Fulfilment> e)
    {
        ConfigureAuditable(e, "fulfilments", tb => tb.HasCheckConstraint("CK_Fulfilments_Status", "status IN ('DRAFT', 'PICKED', 'PACKED', 'DISPATCHED', 'DELIVERED', 'CANCELLED')"));
        e.Property(x => x.OrderId).HasColumnName("order_id");
        e.Property(x => x.WarehouseId).HasColumnName("warehouse_id");
        e.Property(x => x.Status).HasColumnName("status");
        e.Property(x => x.ShippedAt).HasColumnName("shipped_at");
        e.HasOne<Order>()
            .WithMany()
            .HasForeignKey(x => x.OrderId)
            .OnDelete(DeleteBehavior.Restrict);
        e.HasIndex(x => x.TenantId);
        e.HasIndex(x => x.OrderId);
        e.HasIndex(x => x.Status);
    }

    private void ConfigureFulfilmentLine(EntityTypeBuilder<FulfilmentLine> e)
    {
        ConfigureAppendOnly(e, "fulfilment_lines");
        e.Property(x => x.FulfilmentId).HasColumnName("fulfilment_id");
        e.Property(x => x.OrderLineId).HasColumnName("order_line_id");
        e.Property(x => x.Qty).HasColumnName("qty").HasColumnType("numeric(18,4)");
        e.HasOne<Fulfilment>()
            .WithMany()
            .HasForeignKey(x => x.FulfilmentId)
            .OnDelete(DeleteBehavior.Restrict);
        e.HasOne<OrderLine>()
            .WithMany()
            .HasForeignKey(x => x.OrderLineId)
            .OnDelete(DeleteBehavior.Restrict);
        e.HasIndex(x => x.TenantId);
        e.HasIndex(x => x.FulfilmentId);
        e.HasIndex(x => x.OrderLineId);
    }

    private void ConfigureDelivery(EntityTypeBuilder<Delivery> e)
    {
        ConfigureAuditable(e, "deliveries", tb => tb.HasCheckConstraint("CK_Deliveries_Status", "status IN ('CREATED', 'IN_TRANSIT', 'DELIVERED', 'FAILED')"));
        e.Property(x => x.FulfilmentId).HasColumnName("fulfilment_id");
        e.Property(x => x.Courier).HasColumnName("courier");
        e.Property(x => x.TrackingNumber).HasColumnName("tracking_number");
        e.Property(x => x.Status).HasColumnName("status");
        e.Property(x => x.DeliveredAt).HasColumnName("delivered_at");
        e.HasOne<Fulfilment>()
            .WithMany()
            .HasForeignKey(x => x.FulfilmentId)
            .OnDelete(DeleteBehavior.Restrict);
        e.HasIndex(x => x.TenantId);
        e.HasIndex(x => x.FulfilmentId);
        e.HasIndex(x => x.Status);
    }

    private void ConfigureOutbox(EntityTypeBuilder<OutboxEvent> e)
    {
        e.ToTable("outbox_events", "orders", tb => tb.HasCheckConstraint("CK_OutboxEvents_Status", "status IN ('PENDING', 'PUBLISHED', 'FAILED')"));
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
        // Mirrors 09_orders.sql: inbox CHECK ('RECEIVED', 'PROCESSED',
        // 'FAILED'), default 'RECEIVED' — the same as Identity/Catalog/
        // Procurement/Production/Inventory/Warehouse/Pos and the Shared Kernel
        // InboxEvent default.
        e.ToTable("inbox_events", "orders", tb => tb.HasCheckConstraint("CK_InboxEvents_Status", "status IN ('RECEIVED', 'PROCESSED', 'FAILED')"));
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
