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
    public DbSet<DeliverySlot> DeliverySlots => Set<DeliverySlot>();
    public DbSet<ServiceableArea> ServiceableAreas => Set<ServiceableArea>();
    public DbSet<DeliveryChargeRule> DeliveryChargeRules => Set<DeliveryChargeRule>();
    public DbSet<OrderInvoice> OrderInvoices => Set<OrderInvoice>();
    public DbSet<OrderInvoiceLine> OrderInvoiceLines => Set<OrderInvoiceLine>();
    public DbSet<DispatchDocument> DispatchDocuments => Set<DispatchDocument>();
    public DbSet<DeliveryLine> DeliveryLines => Set<DeliveryLine>();
    public DbSet<CodCollection> CodCollections => Set<CodCollection>();
    public DbSet<CourierSettlement> CourierSettlements => Set<CourierSettlement>();
    public DbSet<CourierSettlementLine> CourierSettlementLines => Set<CourierSettlementLine>();
    public DbSet<PickupRequest> PickupRequests => Set<PickupRequest>();
    public DbSet<NotificationLog> NotificationLogs => Set<NotificationLog>();
    public DbSet<ChannelOrderImport> ChannelOrderImports => Set<ChannelOrderImport>();
    public DbSet<OrderLineSubstitution> OrderLineSubstitutions => Set<OrderLineSubstitution>();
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
        ConfigureDeliveryCycle(modelBuilder);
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
        ConfigureAuditable(e, "orders", tb => tb.HasCheckConstraint("CK_Orders_Status", "status IN ('DRAFT', 'CONFIRMED', 'ALLOCATED', 'PARTIALLY_ALLOCATED', 'PICKED', 'PACKED', 'DISPATCHED', 'DELIVERED', 'PARTIALLY_DELIVERED', 'CLOSED', 'CANCELLED')"));
        e.Property(x => x.OrderNumber).HasColumnName("order_number");
        e.Property(x => x.ChannelId).HasColumnName("channel_id");
        e.Property(x => x.B2bCustomerId).HasColumnName("b2b_customer_id");
        e.Property(x => x.CustomerId).HasColumnName("customer_id");
        e.Property(x => x.StoreId).HasColumnName("store_id");
        e.Property(x => x.Status).HasColumnName("status");
        e.Property(x => x.OrderDate).HasColumnName("order_date");
        e.Property(x => x.TotalAmount).HasColumnName("total_amount").HasColumnType("numeric(18,2)");
        e.Property(x => x.IdempotencyKey).HasColumnName("idempotency_key");
        e.Property(x => x.FulfilmentType).HasColumnName("fulfilment_type");
        e.Property(x => x.PaymentMode).HasColumnName("payment_mode");
        e.Property(x => x.SourceType).HasColumnName("source_type");
        e.Property(x => x.DeliveryName).HasColumnName("delivery_name");
        e.Property(x => x.DeliveryPhone).HasColumnName("delivery_phone");
        e.Property(x => x.DeliveryAddress).HasColumnName("delivery_address");
        e.Property(x => x.DeliveryCity).HasColumnName("delivery_city");
        e.Property(x => x.DeliveryPincode).HasColumnName("delivery_pincode");
        e.Property(x => x.DeliveryLatitude).HasColumnName("delivery_latitude").HasColumnType("numeric(10,7)");
        e.Property(x => x.DeliveryLongitude).HasColumnName("delivery_longitude").HasColumnType("numeric(10,7)");
        e.Property(x => x.DeliverySlotId).HasColumnName("delivery_slot_id");
        e.Property(x => x.DeliveryCharge).HasColumnName("delivery_charge").HasColumnType("numeric(18,2)");
        e.Property(x => x.CodFee).HasColumnName("cod_fee").HasColumnType("numeric(18,2)");
        e.Property(x => x.LoyaltyPointsRedeemed).HasColumnName("loyalty_points_redeemed");
        e.Property(x => x.LoyaltyDiscount).HasColumnName("loyalty_discount").HasColumnType("numeric(18,2)");
        e.Property(x => x.PromiseDate).HasColumnName("promise_date");
        e.Property(x => x.CancelReason).HasColumnName("cancel_reason");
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
        e.Property(x => x.TaxRatePercent).HasColumnName("tax_rate_percent").HasColumnType("numeric(9,4)");
        e.Property(x => x.HsnCode).HasColumnName("hsn_code");
        e.Property(x => x.QtyDelivered).HasColumnName("qty_delivered").HasColumnType("numeric(18,4)");
        e.Property(x => x.QtyRefused).HasColumnName("qty_refused").HasColumnType("numeric(18,4)");
        e.Property(x => x.QtyDamaged).HasColumnName("qty_damaged").HasColumnType("numeric(18,4)");
        e.Ignore(x => x.QtyBackordered);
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
        ConfigureAuditable(e, "fulfilments", tb => tb.HasCheckConstraint("CK_Fulfilments_Status", "status IN ('DRAFT', 'PICKED', 'PACKED', 'DISPATCHED', 'DELIVERED', 'PARTIALLY_DELIVERED', 'CANCELLED')"));
        e.Property(x => x.OrderId).HasColumnName("order_id");
        e.Property(x => x.WarehouseId).HasColumnName("warehouse_id");
        e.Property(x => x.Status).HasColumnName("status");
        e.Property(x => x.ShippedAt).HasColumnName("shipped_at");
        e.Property(x => x.CartonCount).HasColumnName("carton_count");
        e.Property(x => x.WeightKg).HasColumnName("weight_kg").HasColumnType("numeric(18,4)");
        e.Property(x => x.Dimensions).HasColumnName("dimensions");
        e.Property(x => x.PackNote).HasColumnName("pack_note");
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
        e.Property(x => x.QtyPicked).HasColumnName("qty_picked").HasColumnType("numeric(18,4)");
        e.Property(x => x.ShortReason).HasColumnName("short_reason");
        e.Ignore(x => x.QtyShort);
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
        ConfigureAuditable(e, "deliveries", tb => tb.HasCheckConstraint("CK_Deliveries_Status", "status IN ('CREATED', 'IN_TRANSIT', 'OUT_FOR_DELIVERY', 'DELIVERED', 'PARTIALLY_DELIVERED', 'FAILED', 'RTO_INITIATED', 'RTO_RECEIVED')"));
        e.Property(x => x.FulfilmentId).HasColumnName("fulfilment_id");
        e.Property(x => x.Courier).HasColumnName("courier");
        e.Property(x => x.TrackingNumber).HasColumnName("tracking_number");
        e.Property(x => x.Status).HasColumnName("status");
        e.Property(x => x.DeliveredAt).HasColumnName("delivered_at");
        e.Property(x => x.RiderId).HasColumnName("rider_id");
        e.Property(x => x.RiderName).HasColumnName("rider_name");
        e.Property(x => x.RiderPhone).HasColumnName("rider_phone");
        e.Property(x => x.AttemptCount).HasColumnName("attempt_count");
        e.Property(x => x.FailureReason).HasColumnName("failure_reason");
        e.Property(x => x.NextAttemptAt).HasColumnName("next_attempt_at");
        e.Property(x => x.PodRecipientName).HasColumnName("pod_recipient_name");
        e.Property(x => x.PodOtpVerified).HasColumnName("pod_otp_verified");
        e.Property(x => x.PodOtpHash).HasColumnName("pod_otp_hash");
        e.Property(x => x.PodOtpExpiresAt).HasColumnName("pod_otp_expires_at");
        e.Property(x => x.PodSignatureRef).HasColumnName("pod_signature_ref");
        e.Property(x => x.PodPhotoRef).HasColumnName("pod_photo_ref");
        e.Property(x => x.PodLatitude).HasColumnName("pod_latitude").HasColumnType("numeric(10,7)");
        e.Property(x => x.PodLongitude).HasColumnName("pod_longitude").HasColumnType("numeric(10,7)");
        e.Property(x => x.PodCapturedAt).HasColumnName("pod_captured_at");
        e.Property(x => x.PodCapturedBy).HasColumnName("pod_captured_by");
        e.Property(x => x.PodIdempotencyKey).HasColumnName("pod_idempotency_key");
        e.Property(x => x.CodAmountDue).HasColumnName("cod_amount_due").HasColumnType("numeric(18,2)");
        e.HasOne<Fulfilment>()
            .WithMany()
            .HasForeignKey(x => x.FulfilmentId)
            .OnDelete(DeleteBehavior.Restrict);
        e.HasIndex(x => x.TenantId);
        e.HasIndex(x => x.FulfilmentId);
        e.HasIndex(x => x.Status);
    }

    // Slice 9 (E7) tables. Column names mirror sql/09_orders.sql Slice 9 block.
    private void ConfigureDeliveryCycle(ModelBuilder mb)
    {
        var slot = mb.Entity<DeliverySlot>();
        ConfigureAuditable(slot, "delivery_slots");
        slot.Property(x => x.StoreId).HasColumnName("store_id");
        slot.Property(x => x.SlotDate).HasColumnName("slot_date");
        slot.Property(x => x.StartTime).HasColumnName("start_time");
        slot.Property(x => x.EndTime).HasColumnName("end_time");
        slot.Property(x => x.Capacity).HasColumnName("capacity");
        slot.Property(x => x.BookedCount).HasColumnName("booked_count");
        slot.Property(x => x.IsActive).HasColumnName("is_active");
        // C7: slot booking is concurrency-guarded — two checkouts racing
        // for the last seat cannot both commit (Version token, same
        // pattern as POS/Customer); the loser answers 409 SLOT_FULL.
        slot.Property(x => x.Version).IsConcurrencyToken();
        slot.HasIndex(x => new { x.TenantId, x.SlotDate });

        var area = mb.Entity<ServiceableArea>();
        ConfigureAuditable(area, "serviceable_areas");
        area.Property(x => x.Pincode).HasColumnName("pincode");
        area.Property(x => x.StoreId).HasColumnName("store_id");
        area.Property(x => x.AreaName).HasColumnName("area_name");
        area.Property(x => x.IsActive).HasColumnName("is_active");
        area.HasIndex(x => new { x.TenantId, x.Pincode });

        var rule = mb.Entity<DeliveryChargeRule>();
        ConfigureAuditable(rule, "delivery_charge_rules");
        rule.Property(x => x.Code).HasColumnName("code");
        rule.Property(x => x.FlatCharge).HasColumnName("flat_charge").HasColumnType("numeric(18,2)");
        rule.Property(x => x.FreeAboveAmount).HasColumnName("free_above_amount").HasColumnType("numeric(18,2)");
        rule.Property(x => x.CodFee).HasColumnName("cod_fee").HasColumnType("numeric(18,2)");
        rule.Property(x => x.PerKmCharge).HasColumnName("per_km_charge").HasColumnType("numeric(18,2)");
        rule.Property(x => x.SlotSurcharge).HasColumnName("slot_surcharge").HasColumnType("numeric(18,2)");
        rule.Property(x => x.IsActive).HasColumnName("is_active");
        rule.HasIndex(x => new { x.TenantId, x.Code });

        var inv = mb.Entity<OrderInvoice>();
        ConfigureAuditable(inv, "order_invoices", tb => tb.HasCheckConstraint("CK_OrderInvoices_Status", "status IN ('ISSUED', 'CANCELLED', 'PARTIALLY_REFUNDED')"));
        inv.Property(x => x.OrderId).HasColumnName("order_id");
        inv.Property(x => x.StoreId).HasColumnName("store_id");
        inv.Property(x => x.InvoiceNumber).HasColumnName("invoice_number");
        inv.Property(x => x.Series).HasColumnName("series");
        inv.Property(x => x.Serial).HasColumnName("serial");
        inv.Property(x => x.Status).HasColumnName("status");
        inv.Property(x => x.GoodsTotal).HasColumnName("goods_total").HasColumnType("numeric(18,2)");
        inv.Property(x => x.TaxableAmount).HasColumnName("taxable_amount").HasColumnType("numeric(18,2)");
        inv.Property(x => x.CgstAmount).HasColumnName("cgst_amount").HasColumnType("numeric(18,2)");
        inv.Property(x => x.SgstAmount).HasColumnName("sgst_amount").HasColumnType("numeric(18,2)");
        inv.Property(x => x.IgstAmount).HasColumnName("igst_amount").HasColumnType("numeric(18,2)");
        inv.Property(x => x.DeliveryCharge).HasColumnName("delivery_charge").HasColumnType("numeric(18,2)");
        inv.Property(x => x.CodFee).HasColumnName("cod_fee").HasColumnType("numeric(18,2)");
        inv.Property(x => x.GrandTotal).HasColumnName("grand_total").HasColumnType("numeric(18,2)");
        inv.Property(x => x.RefundedAmount).HasColumnName("refunded_amount").HasColumnType("numeric(18,2)");
        inv.Property(x => x.PaymentMode).HasColumnName("payment_mode");
        inv.Property(x => x.PlaceOfSupply).HasColumnName("place_of_supply");
        inv.Property(x => x.IssuedAt).HasColumnName("issued_at");
        inv.HasOne<Order>().WithMany().HasForeignKey(x => x.OrderId).OnDelete(DeleteBehavior.Restrict);
        inv.HasIndex(x => new { x.TenantId, x.StoreId, x.Series, x.Serial }).IsUnique();
        inv.HasIndex(x => x.OrderId);

        var invLine = mb.Entity<OrderInvoiceLine>();
        ConfigureAuditable(invLine, "order_invoice_lines");
        invLine.Property(x => x.InvoiceId).HasColumnName("invoice_id");
        invLine.Property(x => x.OrderLineId).HasColumnName("order_line_id");
        invLine.Property(x => x.SkuId).HasColumnName("sku_id");
        invLine.Property(x => x.HsnCode).HasColumnName("hsn_code");
        invLine.Property(x => x.Qty).HasColumnName("qty").HasColumnType("numeric(18,4)");
        invLine.Property(x => x.UnitPrice).HasColumnName("unit_price").HasColumnType("numeric(18,2)");
        invLine.Property(x => x.TaxRatePercent).HasColumnName("tax_rate_percent").HasColumnType("numeric(9,4)");
        invLine.Property(x => x.TaxableAmount).HasColumnName("taxable_amount").HasColumnType("numeric(18,2)");
        invLine.Property(x => x.TaxAmount).HasColumnName("tax_amount").HasColumnType("numeric(18,2)");
        invLine.Property(x => x.LineTotal).HasColumnName("line_total").HasColumnType("numeric(18,2)");
        invLine.HasOne<OrderInvoice>().WithMany().HasForeignKey(x => x.InvoiceId).OnDelete(DeleteBehavior.Restrict);
        invLine.HasIndex(x => x.InvoiceId);

        var doc = mb.Entity<DispatchDocument>();
        ConfigureAuditable(doc, "dispatch_documents");
        doc.Property(x => x.FulfilmentId).HasColumnName("fulfilment_id");
        doc.Property(x => x.OrderId).HasColumnName("order_id");
        doc.Property(x => x.ChallanNumber).HasColumnName("challan_number");
        doc.Property(x => x.ManifestNumber).HasColumnName("manifest_number");
        doc.Property(x => x.VehicleNumber).HasColumnName("vehicle_number");
        doc.Property(x => x.DriverName).HasColumnName("driver_name");
        doc.Property(x => x.DriverPhone).HasColumnName("driver_phone");
        doc.Property(x => x.RouteCode).HasColumnName("route_code");
        doc.Property(x => x.CarrierCode).HasColumnName("carrier_code");
        doc.Property(x => x.AwbNumber).HasColumnName("awb_number");
        doc.Property(x => x.EwayStatus).HasColumnName("eway_status");
        doc.Property(x => x.GatePassNumber).HasColumnName("gate_pass_number");
        doc.HasOne<Fulfilment>().WithMany().HasForeignKey(x => x.FulfilmentId).OnDelete(DeleteBehavior.Restrict);
        doc.HasIndex(x => x.FulfilmentId).IsUnique();

        var dl = mb.Entity<DeliveryLine>();
        ConfigureAuditable(dl, "delivery_lines");
        dl.Property(x => x.DeliveryId).HasColumnName("delivery_id");
        dl.Property(x => x.OrderLineId).HasColumnName("order_line_id");
        dl.Property(x => x.SkuId).HasColumnName("sku_id");
        dl.Property(x => x.QtyDispatched).HasColumnName("qty_dispatched").HasColumnType("numeric(18,4)");
        dl.Property(x => x.QtyDelivered).HasColumnName("qty_delivered").HasColumnType("numeric(18,4)");
        dl.Property(x => x.QtyRefused).HasColumnName("qty_refused").HasColumnType("numeric(18,4)");
        dl.Property(x => x.QtyDamaged).HasColumnName("qty_damaged").HasColumnType("numeric(18,4)");
        dl.Property(x => x.Note).HasColumnName("note");
        dl.HasOne<Delivery>().WithMany().HasForeignKey(x => x.DeliveryId).OnDelete(DeleteBehavior.Restrict);
        dl.HasIndex(x => x.DeliveryId);

        var cod = mb.Entity<CodCollection>();
        ConfigureAuditable(cod, "cod_collections", tb => tb.HasCheckConstraint("CK_CodCollections_Status", "status IN ('DUE', 'COLLECTED', 'SHORT', 'SETTLED')"));
        cod.Property(x => x.DeliveryId).HasColumnName("delivery_id");
        cod.Property(x => x.OrderId).HasColumnName("order_id");
        cod.Property(x => x.AmountDue).HasColumnName("amount_due").HasColumnType("numeric(18,2)");
        cod.Property(x => x.AmountCollected).HasColumnName("amount_collected").HasColumnType("numeric(18,2)");
        cod.Property(x => x.Status).HasColumnName("status");
        cod.Property(x => x.Method).HasColumnName("method");
        cod.Property(x => x.Reference).HasColumnName("reference");
        cod.Property(x => x.CollectedBy).HasColumnName("collected_by");
        cod.Property(x => x.CollectedAt).HasColumnName("collected_at");
        cod.HasOne<Delivery>().WithMany().HasForeignKey(x => x.DeliveryId).OnDelete(DeleteBehavior.Restrict);
        cod.HasIndex(x => x.DeliveryId).IsUnique();
        cod.HasIndex(x => x.Status);

        var set = mb.Entity<CourierSettlement>();
        ConfigureAuditable(set, "courier_settlements", tb => tb.HasCheckConstraint("CK_CourierSettlements_Status", "status IN ('DRAFT', 'MATCHED', 'SHORTAGE', 'APPROVED')"));
        set.Property(x => x.Courier).HasColumnName("courier");
        set.Property(x => x.RemittanceReference).HasColumnName("remittance_reference");
        set.Property(x => x.ExpectedAmount).HasColumnName("expected_amount").HasColumnType("numeric(18,2)");
        set.Property(x => x.RemittedAmount).HasColumnName("remitted_amount").HasColumnType("numeric(18,2)");
        set.Ignore(x => x.ShortageAmount);
        set.Property(x => x.CourierChargePayable).HasColumnName("courier_charge_payable").HasColumnType("numeric(18,2)");
        set.Property(x => x.Status).HasColumnName("status");
        set.Property(x => x.ApprovedBy).HasColumnName("approved_by");
        set.HasIndex(x => new { x.TenantId, x.RemittanceReference });

        var setLine = mb.Entity<CourierSettlementLine>();
        ConfigureAuditable(setLine, "courier_settlement_lines");
        setLine.Property(x => x.SettlementId).HasColumnName("settlement_id");
        setLine.Property(x => x.CodCollectionId).HasColumnName("cod_collection_id");
        setLine.Property(x => x.Amount).HasColumnName("amount").HasColumnType("numeric(18,2)");
        setLine.HasOne<CourierSettlement>().WithMany().HasForeignKey(x => x.SettlementId).OnDelete(DeleteBehavior.Restrict);
        setLine.HasIndex(x => x.SettlementId);

        var pick = mb.Entity<PickupRequest>();
        ConfigureAuditable(pick, "pickup_requests", tb => tb.HasCheckConstraint("CK_PickupRequests_Status", "status IN ('SCHEDULED', 'PICKED_UP', 'FAILED', 'CANCELLED')"));
        pick.Property(x => x.OrderId).HasColumnName("order_id");
        pick.Property(x => x.ReturnId).HasColumnName("return_id");
        pick.Property(x => x.DeliveryId).HasColumnName("delivery_id");
        pick.Property(x => x.PickupType).HasColumnName("pickup_type");
        pick.Property(x => x.Status).HasColumnName("status");
        pick.Property(x => x.SlotId).HasColumnName("slot_id");
        pick.Property(x => x.Address).HasColumnName("address");
        pick.Property(x => x.Phone).HasColumnName("phone");
        pick.Property(x => x.Courier).HasColumnName("courier");
        pick.Property(x => x.FailureReason).HasColumnName("failure_reason");
        pick.Property(x => x.PickedUpAt).HasColumnName("picked_up_at");
        pick.HasOne<Order>().WithMany().HasForeignKey(x => x.OrderId).OnDelete(DeleteBehavior.Restrict);
        pick.HasIndex(x => x.Status);

        var notif = mb.Entity<NotificationLog>();
        ConfigureAuditable(notif, "notification_logs");
        notif.Property(x => x.OrderId).HasColumnName("order_id");
        notif.Property(x => x.Channel).HasColumnName("channel");
        notif.Property(x => x.TemplateCode).HasColumnName("template_code");
        notif.Property(x => x.Recipient).HasColumnName("recipient");
        notif.Property(x => x.Status).HasColumnName("status");
        notif.HasIndex(x => x.OrderId);

        var imp = mb.Entity<ChannelOrderImport>();
        ConfigureAuditable(imp, "channel_order_imports", tb => tb.HasCheckConstraint("CK_ChannelOrderImports_Status", "status IN ('RECEIVED', 'MAPPING_REQUIRED', 'IMPORTED', 'REJECTED')"));
        imp.Property(x => x.ChannelId).HasColumnName("channel_id");
        imp.Property(x => x.ExternalOrderId).HasColumnName("external_order_id");
        imp.Property(x => x.Status).HasColumnName("status");
        imp.Property(x => x.OrderId).HasColumnName("order_id");
        imp.Property(x => x.MappingNote).HasColumnName("mapping_note");
        imp.Property(x => x.PayloadJson).HasColumnName("payload_json").HasColumnType("jsonb");
        imp.HasOne<Channel>().WithMany().HasForeignKey(x => x.ChannelId).OnDelete(DeleteBehavior.Restrict);
        imp.HasIndex(x => new { x.TenantId, x.ChannelId, x.ExternalOrderId }).IsUnique();
        imp.HasIndex(x => x.Status);

        var sub = mb.Entity<OrderLineSubstitution>();
        ConfigureAuditable(sub, "order_line_substitutions");
        sub.Property(x => x.OrderLineId).HasColumnName("order_line_id");
        sub.Property(x => x.SubstituteSkuId).HasColumnName("substitute_sku_id");
        sub.Property(x => x.Qty).HasColumnName("qty").HasColumnType("numeric(18,4)");
        sub.Property(x => x.Reason).HasColumnName("reason");
        sub.Property(x => x.ApprovedBy).HasColumnName("approved_by");
        sub.HasOne<OrderLine>().WithMany().HasForeignKey(x => x.OrderLineId).OnDelete(DeleteBehavior.Restrict);
        sub.HasIndex(x => x.OrderLineId);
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
