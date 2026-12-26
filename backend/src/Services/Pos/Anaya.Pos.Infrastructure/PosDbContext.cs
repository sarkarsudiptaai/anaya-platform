using Anaya.Pos.Application;
using Anaya.Pos.Application.Repositories;
using Anaya.Pos.Domain;
using Anaya.Shared.Kernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Anaya.Pos.Infrastructure;

/// <summary>
/// Maps to the existing tables created by sql/08_pos.sql. The schema is managed
/// by those SQL files (Babi runs them); this context NEVER calls EnsureCreated or
/// Migrate, and there are no EF migrations in this service.
///
/// Cross-service references (identity.stores, master.tills, customer.customers,
/// catalog.skus, inventory.batches) are plain uuid columns with no FK. The
/// in-service FKs are day_sessions ← sales, sales ← sale_lines / sale_payments /
/// voids.
///
/// Every entity uses ConfigureAuditable — all seven tables carry the standard
/// audit columns and no table has a database-generated column.
///
/// Note: the entity for the voids table is qualified as <c>Domain.Void</c>
/// wherever it appears: the bare name would be ambiguous with
/// <c>System.Void</c>.
/// </summary>
public sealed class PosDbContext : DbContext, IPosDbContext, IUnitOfWork
{
    private readonly ITenantProvider _tenantProvider;
    private readonly IActorProvider? _actorProvider;

    public PosDbContext(DbContextOptions<PosDbContext> options, ITenantProvider tenantProvider,
        IActorProvider? actorProvider = null)
        : base(options)
    {
        _tenantProvider = tenantProvider;
        _actorProvider = actorProvider;
    }

    public DbSet<DaySession> DaySessions => Set<DaySession>();
    public DbSet<Sale> Sales => Set<Sale>();
    public DbSet<SaleLine> SaleLines => Set<SaleLine>();
    public DbSet<SalePayment> SalePayments => Set<SalePayment>();
    public DbSet<Domain.Void> Voids => Set<Domain.Void>();
    public DbSet<OfflineSyncQueue> OfflineSyncQueue => Set<OfflineSyncQueue>();
    public DbSet<SyncConflict> SyncConflicts => Set<SyncConflict>();
    public DbSet<PosAuditLog> PosAuditLogs => Set<PosAuditLog>();
    public DbSet<EnrolledDevice> EnrolledDevices => Set<EnrolledDevice>();
    public DbSet<StoreAssortment> StoreAssortments => Set<StoreAssortment>();
    public DbSet<StorePriceListAssignment> StorePriceListAssignments => Set<StorePriceListAssignment>();
    public DbSet<MasterPackItem> MasterPackItems => Set<MasterPackItem>();
    public DbSet<MasterChange> MasterChanges => Set<MasterChange>();
    public DbSet<DeviceSyncAck> DeviceSyncAcks => Set<DeviceSyncAck>();
    public DbSet<OfflineIngestion> OfflineIngestions => Set<OfflineIngestion>();
    public DbSet<HandheldTask> HandheldTasks => Set<HandheldTask>();
    public DbSet<LabelPrintJob> LabelPrintJobs => Set<LabelPrintJob>();
    public DbSet<ShiftSession> ShiftSessions => Set<ShiftSession>();
    public DbSet<CashMovement> CashMovements => Set<CashMovement>();
    public DbSet<DayCloseReport> DayCloseReports => Set<DayCloseReport>();
    public DbSet<InvoiceSeries> InvoiceSeries => Set<InvoiceSeries>();
    public DbSet<SaleLineVoid> SaleLineVoids => Set<SaleLineVoid>();
    public DbSet<OutboxEvent> OutboxEvents => Set<OutboxEvent>();
    public DbSet<InboxEvent> InboxEvents => Set<InboxEvent>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ConfigureDaySession(modelBuilder.Entity<DaySession>());
        ConfigureSale(modelBuilder.Entity<Sale>());
        ConfigureSaleLine(modelBuilder.Entity<SaleLine>());
        ConfigureSalePayment(modelBuilder.Entity<SalePayment>());
        ConfigureVoid(modelBuilder.Entity<Domain.Void>());
        ConfigureOfflineSyncQueue(modelBuilder.Entity<OfflineSyncQueue>());
        ConfigureSyncConflict(modelBuilder.Entity<SyncConflict>());
        ConfigurePosAuditLog(modelBuilder.Entity<PosAuditLog>());
        ConfigureEnrolledDevice(modelBuilder.Entity<EnrolledDevice>());
        ConfigureStoreAssortment(modelBuilder.Entity<StoreAssortment>());
        ConfigureStorePriceListAssignment(modelBuilder.Entity<StorePriceListAssignment>());
        ConfigureMasterPackItem(modelBuilder.Entity<MasterPackItem>());
        ConfigureMasterChange(modelBuilder.Entity<MasterChange>());
        ConfigureDeviceSyncAck(modelBuilder.Entity<DeviceSyncAck>());
        ConfigureOfflineIngestion(modelBuilder.Entity<OfflineIngestion>());
        ConfigureHandheldTask(modelBuilder.Entity<HandheldTask>());
        ConfigureLabelPrintJob(modelBuilder.Entity<LabelPrintJob>());
        ConfigureShiftSession(modelBuilder.Entity<ShiftSession>());
        ConfigureCashMovement(modelBuilder.Entity<CashMovement>());
        ConfigureDayCloseReport(modelBuilder.Entity<DayCloseReport>());
        ConfigureInvoiceSeries(modelBuilder.Entity<InvoiceSeries>());
        ConfigureSaleLineVoid(modelBuilder.Entity<SaleLineVoid>());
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
                    // CreatedBy/UpdatedBy from the JWT actor (S-E2.1); workers
                    // have no actor and leave them null rather than forging.
                    auditable.CreatedBy ??= _actorProvider?.ActorId;
                    auditable.UpdatedBy ??= _actorProvider?.ActorId;
                }
            }
            else if (entry.State == EntityState.Modified)
            {
                if (entry.Entity is IAuditable modified)
                {
                    modified.UpdatedAt = now;
                    modified.Version++;
                    if (_actorProvider?.ActorId is not null)
                    {
                        modified.UpdatedBy = _actorProvider.ActorId;
                    }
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
        entity.ToTable(table, "pos", tb => tableConfig?.Invoke(tb));
        entity.HasKey("Id");
        entity.Property<Guid>("Id").HasColumnName("id").HasDefaultValueSql("gen_random_uuid()");
        entity.Property(e => e.TenantId).HasColumnName("tenant_id");
        entity.Property(e => e.CreatedAt).HasColumnName("created_at");
        entity.Property(e => e.UpdatedAt).HasColumnName("updated_at");
        entity.Property(e => e.CreatedBy).HasColumnName("created_by");
        entity.Property(e => e.UpdatedBy).HasColumnName("updated_by");
        // Optimistic concurrency (S-E2.12): Version is the token; a stale
        // writer gets DbUpdateConcurrencyException, mapped to 409.
        entity.Property(e => e.Version).HasColumnName("version").IsConcurrencyToken();
        entity.HasQueryFilter(e => e.TenantId == _tenantProvider.TenantId);
    }

    private void ConfigureDaySession(EntityTypeBuilder<DaySession> e)
    {
        ConfigureAuditable(e, "day_sessions", tb => tb.HasCheckConstraint("CK_DaySessions_Status", "status IN ('OPEN', 'CLOSED')"));
        e.Property(x => x.StoreId).HasColumnName("store_id");
        e.Property(x => x.TillId).HasColumnName("till_id");
        e.Property(x => x.OpenedBy).HasColumnName("opened_by");
        e.Property(x => x.BusinessDate).HasColumnName("business_date");
        e.Property(x => x.ClosedBy).HasColumnName("closed_by");
        e.Property(x => x.CloseOverrideReason).HasColumnName("close_override_reason");
        e.Property(x => x.CloseApprovedBy).HasColumnName("close_approved_by");
        e.Property(x => x.ReopenOfSessionId).HasColumnName("reopen_of_session_id");
        e.Property(x => x.ReopenReason).HasColumnName("reopen_reason");
        e.Property(x => x.ReopenApprovedBy).HasColumnName("reopen_approved_by");
        // DB-enforced single OPEN session per till (S-E5.1) — the race the
        // handler check alone cannot close.
        e.HasIndex(x => new { x.TenantId, x.TillId }).IsUnique()
            .HasFilter("status = 'OPEN'").HasDatabaseName("uq_day_sessions_one_open_per_till");
        e.HasIndex(x => new { x.TillId, x.BusinessDate });
        e.Property(x => x.OpenedAt).HasColumnName("opened_at");
        e.Property(x => x.OpeningCash).HasColumnName("opening_cash").HasColumnType("numeric(18,2)");
        e.Property(x => x.Status).HasColumnName("status");
        e.Property(x => x.ClosedAt).HasColumnName("closed_at");
        e.Property(x => x.ClosingCash).HasColumnName("closing_cash").HasColumnType("numeric(18,2)");
        e.Property(x => x.ExpectedCash).HasColumnName("expected_cash").HasColumnType("numeric(18,2)");
        e.Property(x => x.Variance).HasColumnName("variance").HasColumnType("numeric(18,2)");
        e.Property(x => x.DenominationCount).HasColumnName("denomination_count").HasColumnType("jsonb");
        e.Property(x => x.VarianceReason).HasColumnName("variance_reason");
        e.Property(x => x.VarianceApprovedBy).HasColumnName("variance_approved_by");
        e.Property(x => x.ZNumber).HasColumnName("z_number");
        e.Property(x => x.ZPrintCount).HasColumnName("z_print_count");
        e.HasIndex(x => x.TenantId);
        e.HasIndex(x => x.StoreId);
        e.HasIndex(x => x.TillId);
        e.HasIndex(x => x.Status);
    }

    private void ConfigureSale(EntityTypeBuilder<Sale> e)
    {
        ConfigureAuditable(e, "sales", tb => tb.HasCheckConstraint("CK_Sales_Status", "status IN ('DRAFT', 'HELD', 'COMPLETED', 'VOIDED', 'RETURNED')"));
        e.Property(x => x.InvoiceNumber).HasColumnName("invoice_number");
        e.Property(x => x.StoreId).HasColumnName("store_id");
        e.Property(x => x.TillId).HasColumnName("till_id");
        e.Property(x => x.DaySessionId).HasColumnName("day_session_id");
        e.Property(x => x.CustomerId).HasColumnName("customer_id");
        e.Property(x => x.CustomerPhone).HasColumnName("customer_phone");
        e.Property(x => x.CustomerAttachedAt).HasColumnName("customer_attached_at");
        e.Property(x => x.Status).HasColumnName("status");
        e.Property(x => x.Subtotal).HasColumnName("subtotal").HasColumnType("numeric(18,2)");
        e.Property(x => x.DiscountTotal).HasColumnName("discount_total").HasColumnType("numeric(18,2)");
        e.Property(x => x.TaxTotal).HasColumnName("tax_total").HasColumnType("numeric(18,2)");
        e.Property(x => x.GrandTotal).HasColumnName("grand_total").HasColumnType("numeric(18,2)");
        e.Property(x => x.OfflineCreated).HasColumnName("offline_created");
        e.Property(x => x.SyncedAt).HasColumnName("synced_at");
        e.Property(x => x.DeviceId).HasColumnName("device_id");
        e.Property(x => x.ClientDocumentId).HasColumnName("client_document_id");
        e.Property(x => x.DeviceSequence).HasColumnName("device_sequence");
        e.Property(x => x.BusinessDate).HasColumnName("business_date");
        e.Property(x => x.IdempotencyKey).HasColumnName("idempotency_key");
        e.Property(x => x.CashierId).HasColumnName("cashier_id");
        e.Property(x => x.ShiftId).HasColumnName("shift_id");
        e.Property(x => x.IsTraining).HasColumnName("is_training");
        e.Property(x => x.HoldReason).HasColumnName("hold_reason");
        e.Property(x => x.RecallCode).HasColumnName("recall_code");
        e.Property(x => x.HeldAt).HasColumnName("held_at");
        e.Property(x => x.HeldBy).HasColumnName("held_by");
        e.Property(x => x.HoldExpiresAt).HasColumnName("hold_expires_at");
        e.Property(x => x.InvoiceSeries).HasColumnName("invoice_series");
        e.Property(x => x.InvoiceSerial).HasColumnName("invoice_serial");
        e.Property(x => x.ReceiptPrintCount).HasColumnName("receipt_print_count");
        e.HasOne<DaySession>()
            .WithMany()
            .HasForeignKey(x => x.DaySessionId)
            .OnDelete(DeleteBehavior.Restrict);
        // Invoice uniqueness scoped tenant+store (S-E2.7): two stores may
        // bill the same serial in their own series.
        e.HasIndex(x => new { x.TenantId, x.StoreId, x.InvoiceNumber }).IsUnique()
            .HasDatabaseName("uq_sales_tenant_store_invoice");
        e.HasIndex(x => new { x.TenantId, x.StoreId, x.InvoiceSeries, x.InvoiceSerial })
            .IsUnique().HasFilter("invoice_serial IS NOT NULL")
            .HasDatabaseName("uq_sales_invoice_serial");
        e.HasIndex(x => x.IdempotencyKey).IsUnique();
        e.HasIndex(x => x.TenantId);
        e.HasIndex(x => x.StoreId);
        e.HasIndex(x => x.DaySessionId);
        e.HasIndex(x => x.CustomerId);
        e.HasIndex(x => x.Status);
    }

    private void ConfigureSaleLine(EntityTypeBuilder<SaleLine> e)
    {
        ConfigureAuditable(e, "sale_lines", tb => tb.HasCheckConstraint(
            "CK_SaleLines_QtyReturned", "qty_returned >= 0 AND qty_returned <= qty"));
        e.Property(x => x.SaleId).HasColumnName("sale_id");
        e.Property(x => x.SkuId).HasColumnName("sku_id");
        e.Property(x => x.Qty).HasColumnName("qty").HasColumnType("numeric(18,4)");
        e.Property(x => x.QtyReturned).HasColumnName("qty_returned").HasColumnType("numeric(18,4)");
        e.Property(x => x.UnitPrice).HasColumnName("unit_price").HasColumnType("numeric(18,2)");
        e.Property(x => x.Discount).HasColumnName("discount").HasColumnType("numeric(18,2)");
        e.Property(x => x.TaxRate).HasColumnName("tax_rate").HasColumnType("numeric(5,2)");
        e.Property(x => x.TaxAmount).HasColumnName("tax_amount").HasColumnType("numeric(18,2)");
        e.Property(x => x.LineTotal).HasColumnName("line_total").HasColumnType("numeric(18,2)");
        e.Property(x => x.BatchId).HasColumnName("batch_id");
        e.Property(x => x.HsnCode).HasColumnName("hsn_code");
        e.Property(x => x.TaxableValue).HasColumnName("taxable_value").HasColumnType("numeric(18,2)");
        e.Property(x => x.CgstAmount).HasColumnName("cgst_amount").HasColumnType("numeric(18,2)");
        e.Property(x => x.SgstAmount).HasColumnName("sgst_amount").HasColumnType("numeric(18,2)");
        e.Property(x => x.IgstAmount).HasColumnName("igst_amount").HasColumnType("numeric(18,2)");
        e.Property(x => x.CessAmount).HasColumnName("cess_amount").HasColumnType("numeric(18,2)");
        e.Property(x => x.CessRate).HasColumnName("cess_rate").HasColumnType("numeric(5,2)");
        e.Property(x => x.TaxInclusive).HasColumnName("tax_inclusive");
        e.Property(x => x.PriceSource).HasColumnName("price_source");
        e.Property(x => x.PriceListId).HasColumnName("price_list_id");
        e.Property(x => x.PackVersion).HasColumnName("pack_version");
        e.Property(x => x.ClientUnitPrice).HasColumnName("client_unit_price").HasColumnType("numeric(18,2)");
        e.Property(x => x.DiscountReasonCode).HasColumnName("discount_reason_code");
        e.Property(x => x.PromotionCode).HasColumnName("promotion_code");
        e.Property(x => x.SellUomId).HasColumnName("sell_uom_id");
        e.Property(x => x.PackMultiplier).HasColumnName("pack_multiplier").HasColumnType("numeric(18,4)");
        e.Property(x => x.SerialNumber).HasColumnName("serial_number");
        e.Property(x => x.ExpiryDate).HasColumnName("expiry_date");
        e.HasOne<Sale>()
            .WithMany()
            .HasForeignKey(x => x.SaleId)
            .OnDelete(DeleteBehavior.Restrict);
        e.HasIndex(x => x.TenantId);
        e.HasIndex(x => x.SaleId);
        e.HasIndex(x => x.SkuId);
    }

    private void ConfigureSalePayment(EntityTypeBuilder<SalePayment> e)
    {
        ConfigureAuditable(e, "sale_payments", tb =>
        {
            tb.HasCheckConstraint("CK_SalePayments_Method", "method IN ('CASH', 'UPI', 'CARD', 'VOUCHER', 'CREDIT', 'POINTS', 'COUPON', 'GIFT_CARD')");
            tb.HasCheckConstraint("CK_SalePayments_Status", "status IN ('AUTHORISED', 'CAPTURED', 'FAILED', 'REFUNDED')");
        });
        e.Property(x => x.SaleId).HasColumnName("sale_id");
        e.Property(x => x.Method).HasColumnName("method");
        e.Property(x => x.Amount).HasColumnName("amount").HasColumnType("numeric(18,2)");
        e.Property(x => x.Reference).HasColumnName("reference");
        e.Property(x => x.Status).HasColumnName("status");
        e.Property(x => x.DueDate).HasColumnName("due_date");
        e.Property(x => x.AuthorisedAt).HasColumnName("authorised_at");
        e.HasOne<Sale>()
            .WithMany()
            .HasForeignKey(x => x.SaleId)
            .OnDelete(DeleteBehavior.Restrict);
        e.HasIndex(x => x.TenantId);
        e.HasIndex(x => x.SaleId);
        // Electronic tender reference spends once (S-E2.8/S-E2.9).
        e.HasIndex(x => new { x.TenantId, x.Method, x.Reference }).IsUnique()
            .HasFilter("reference IS NOT NULL AND method <> 'CASH' AND status <> 'FAILED'")
            .HasDatabaseName("uq_sale_payments_tender_reference");
    }

    private void ConfigureVoid(EntityTypeBuilder<Domain.Void> e)
    {
        ConfigureAuditable(e, "voids");
        e.Property(x => x.SaleId).HasColumnName("sale_id");
        e.Property(x => x.ReasonCode).HasColumnName("reason_code");
        e.Property(x => x.VoidedBy).HasColumnName("voided_by");
        e.Property(x => x.ApprovedBy).HasColumnName("approved_by");
        e.Property(x => x.VoidedAt).HasColumnName("voided_at");
        e.HasOne<Sale>()
            .WithMany()
            .HasForeignKey(x => x.SaleId)
            .OnDelete(DeleteBehavior.Restrict);
        e.HasIndex(x => x.TenantId);
        e.HasIndex(x => x.SaleId);
    }

    private void ConfigureOfflineSyncQueue(EntityTypeBuilder<OfflineSyncQueue> e)
    {
        ConfigureAuditable(e, "offline_sync_queue", tb => tb.HasCheckConstraint("CK_OfflineSyncQueue_Status", "status IN ('QUEUED', 'SYNCED', 'FAILED', 'CONFLICT')"));
        e.Property(x => x.DocumentType).HasColumnName("document_type");
        e.Property(x => x.DocumentId).HasColumnName("document_id");
        e.Property(x => x.Payload).HasColumnName("payload").HasColumnType("jsonb");
        e.Property(x => x.Status).HasColumnName("status");
        e.Property(x => x.Attempts).HasColumnName("attempts");
        e.Property(x => x.LastError).HasColumnName("last_error");
        e.HasIndex(x => x.TenantId);
        e.HasIndex(x => x.Status);
        e.HasIndex(x => new { x.DocumentType, x.DocumentId });
    }

    private void ConfigureSyncConflict(EntityTypeBuilder<SyncConflict> e)
    {
        ConfigureAuditable(e, "sync_conflicts", tb => tb.HasCheckConstraint("CK_SyncConflicts_Status", "status IN ('OPEN', 'RESOLVED')"));
        e.Property(x => x.DocumentType).HasColumnName("document_type");
        e.Property(x => x.DocumentId).HasColumnName("document_id");
        e.Property(x => x.LocalPayload).HasColumnName("local_payload").HasColumnType("jsonb");
        e.Property(x => x.ServerPayload).HasColumnName("server_payload").HasColumnType("jsonb");
        e.Property(x => x.Status).HasColumnName("status");
        e.Property(x => x.ResolvedBy).HasColumnName("resolved_by");
        e.Property(x => x.Resolution).HasColumnName("resolution");
        e.Property(x => x.ConflictType).HasColumnName("conflict_type");
        e.Property(x => x.DeviceId).HasColumnName("device_id");
        e.Property(x => x.IngestionId).HasColumnName("ingestion_id");
        e.Property(x => x.Detail).HasColumnName("detail");
        e.Property(x => x.ExecutedAction).HasColumnName("executed_action");
        e.Property(x => x.ExecutedAt).HasColumnName("executed_at");
        e.HasIndex(x => x.TenantId);
        e.HasIndex(x => x.Status);
        e.HasIndex(x => new { x.DocumentType, x.DocumentId });
    }

    private void ConfigurePosAuditLog(EntityTypeBuilder<PosAuditLog> e)
    {
        e.ToTable("pos_audit_log", "pos");
        e.HasKey(x => x.Id);
        e.Property(x => x.Id).HasColumnName("id").HasDefaultValueSql("gen_random_uuid()");
        e.Property(x => x.TenantId).HasColumnName("tenant_id");
        e.Property(x => x.StoreId).HasColumnName("store_id");
        e.Property(x => x.TillId).HasColumnName("till_id");
        e.Property(x => x.ActorId).HasColumnName("actor_id");
        e.Property(x => x.ApproverId).HasColumnName("approver_id");
        e.Property(x => x.Action).HasColumnName("action");
        e.Property(x => x.EntityType).HasColumnName("entity_type");
        e.Property(x => x.EntityId).HasColumnName("entity_id");
        e.Property(x => x.Reason).HasColumnName("reason");
        e.Property(x => x.Details).HasColumnName("details");
        e.Property(x => x.CreatedAt).HasColumnName("created_at");
        e.HasQueryFilter(x => x.TenantId == _tenantProvider.TenantId);
        e.HasIndex(x => new { x.StoreId, x.CreatedAt });
        e.HasIndex(x => new { x.ActorId, x.CreatedAt });
        e.HasIndex(x => x.Action);
    }

    // ---- Slice 4: devices + master sync (S-E3.1–S-E3.3) ----
    private void ConfigureEnrolledDevice(EntityTypeBuilder<EnrolledDevice> e)
    {
        ConfigureAuditable(e, "enrolled_devices", tb =>
        {
            tb.HasCheckConstraint("CK_EnrolledDevices_Type", "device_type IN ('TILL', 'HANDHELD')");
            tb.HasCheckConstraint("CK_EnrolledDevices_Status", "status IN ('PENDING', 'ACTIVE', 'REVOKED')");
        });
        e.Property(x => x.StoreId).HasColumnName("store_id");
        e.Property(x => x.TillId).HasColumnName("till_id");
        e.Property(x => x.DeviceType).HasColumnName("device_type");
        e.Property(x => x.Code).HasColumnName("code");
        e.Property(x => x.Name).HasColumnName("name");
        e.Property(x => x.Status).HasColumnName("status");
        e.Property(x => x.EnrolmentCodeHash).HasColumnName("enrolment_code_hash");
        e.Property(x => x.EnrolmentExpiresAt).HasColumnName("enrolment_expires_at");
        e.Property(x => x.CredentialHash).HasColumnName("credential_hash");
        e.Property(x => x.PriceListId).HasColumnName("price_list_id");
        e.Property(x => x.Capabilities).HasColumnName("capabilities").HasColumnType("jsonb");
        e.Property(x => x.PeripheralProfile).HasColumnName("peripheral_profile").HasColumnType("jsonb");
        e.Property(x => x.AppVersion).HasColumnName("app_version");
        e.Property(x => x.Platform).HasColumnName("platform");
        e.Property(x => x.LastSeenAt).HasColumnName("last_seen_at");
        e.Property(x => x.AckedPackVersion).HasColumnName("acked_pack_version");
        e.Property(x => x.AckedAt).HasColumnName("acked_at");
        e.Property(x => x.QueueDepth).HasColumnName("queue_depth");
        e.Property(x => x.OldestQueuedAt).HasColumnName("oldest_queued_at");
        e.Property(x => x.QueuedValue).HasColumnName("queued_value").HasColumnType("numeric(18,2)");
        e.Property(x => x.PrinterStatus).HasColumnName("printer_status");
        e.Property(x => x.LastIngestedSequence).HasColumnName("last_ingested_sequence");
        e.Property(x => x.LastIngestedAt).HasColumnName("last_ingested_at");
        e.Property(x => x.RevokedAt).HasColumnName("revoked_at");
        e.Property(x => x.RevokeReason).HasColumnName("revoke_reason");
        e.HasIndex(x => new { x.TenantId, x.Code }).IsUnique();
        e.HasIndex(x => new { x.TenantId, x.TillId }).IsUnique()
            .HasFilter("till_id IS NOT NULL AND status <> 'REVOKED'")
            .HasDatabaseName("uq_enrolled_devices_one_live_per_till");
        e.HasIndex(x => new { x.StoreId, x.Status });
    }

    private void ConfigureStoreAssortment(EntityTypeBuilder<StoreAssortment> e)
    {
        ConfigureAuditable(e, "store_assortments", tb => tb.HasCheckConstraint(
            "CK_StoreAssortments_Status",
            "status IN ('LISTED', 'DELISTED', 'BLOCKED', 'RECALLED')"));
        e.Property(x => x.StoreId).HasColumnName("store_id");
        e.Property(x => x.SkuId).HasColumnName("sku_id");
        e.Property(x => x.Status).HasColumnName("status");
        e.Property(x => x.Reason).HasColumnName("reason");
        e.HasIndex(x => new { x.TenantId, x.StoreId, x.SkuId }).IsUnique();
        e.HasIndex(x => new { x.StoreId, x.Status });
    }

    private void ConfigureStorePriceListAssignment(EntityTypeBuilder<StorePriceListAssignment> e)
    {
        ConfigureAuditable(e, "store_price_list_assignments");
        e.Property(x => x.StoreId).HasColumnName("store_id");
        e.Property(x => x.PriceListId).HasColumnName("price_list_id");
        e.Property(x => x.EffectiveFrom).HasColumnName("effective_from");
        e.HasIndex(x => new { x.TenantId, x.StoreId }).IsUnique();
    }

    private void ConfigureMasterPackItem(EntityTypeBuilder<MasterPackItem> e)
    {
        ConfigureAuditable(e, "master_pack_items");
        e.Property(x => x.ScopeKey).HasColumnName("scope_key");
        e.Property(x => x.EntityType).HasColumnName("entity_type");
        e.Property(x => x.EntityId).HasColumnName("entity_id");
        e.Property(x => x.SkuId).HasColumnName("sku_id");
        e.Property(x => x.Payload).HasColumnName("payload").HasColumnType("jsonb");
        e.Property(x => x.IsSellable).HasColumnName("is_sellable");
        e.Property(x => x.IsForced).HasColumnName("is_forced");
        e.Property(x => x.PackVersion).HasColumnName("pack_version");
        e.HasIndex(x => new { x.TenantId, x.ScopeKey, x.EntityType, x.EntityId }).IsUnique();
        e.HasIndex(x => x.SkuId);
    }

    private void ConfigureMasterChange(EntityTypeBuilder<MasterChange> e)
    {
        e.ToTable("master_changes", "pos", tb => tb.HasCheckConstraint(
            "CK_MasterChanges_Operation", "operation IN ('UPSERT', 'DELETE', 'BLOCK')"));
        e.HasKey(x => x.Id);
        e.Property(x => x.Id).HasColumnName("id").HasDefaultValueSql("gen_random_uuid()");
        e.Property(x => x.TenantId).HasColumnName("tenant_id");
        // Monotonic pack version: DB identity sequence, populated on save.
        e.Property(x => x.PackVersion).HasColumnName("pack_version")
            .ValueGeneratedOnAdd().UseIdentityColumn();
        e.Property(x => x.ScopeKey).HasColumnName("scope_key");
        e.Property(x => x.EntityType).HasColumnName("entity_type");
        e.Property(x => x.EntityId).HasColumnName("entity_id");
        e.Property(x => x.SkuId).HasColumnName("sku_id");
        e.Property(x => x.Operation).HasColumnName("operation");
        e.Property(x => x.Payload).HasColumnName("payload").HasColumnType("jsonb");
        e.Property(x => x.IsForced).HasColumnName("is_forced");
        e.Property(x => x.EffectiveFrom).HasColumnName("effective_from");
        e.Property(x => x.CreatedAt).HasColumnName("created_at");
        e.HasQueryFilter(x => x.TenantId == _tenantProvider.TenantId);
        e.HasIndex(x => x.PackVersion).IsUnique();
        e.HasIndex(x => new { x.TenantId, x.ScopeKey, x.PackVersion });
    }

    private void ConfigureDeviceSyncAck(EntityTypeBuilder<DeviceSyncAck> e)
    {
        e.ToTable("device_sync_acks", "pos");
        e.HasKey(x => x.Id);
        e.Property(x => x.Id).HasColumnName("id").HasDefaultValueSql("gen_random_uuid()");
        e.Property(x => x.TenantId).HasColumnName("tenant_id");
        e.Property(x => x.DeviceId).HasColumnName("device_id");
        e.Property(x => x.PackVersion).HasColumnName("pack_version");
        e.Property(x => x.Checksum).HasColumnName("checksum");
        e.Property(x => x.CreatedAt).HasColumnName("created_at");
        e.HasQueryFilter(x => x.TenantId == _tenantProvider.TenantId);
        e.HasIndex(x => new { x.DeviceId, x.PackVersion });
        e.HasOne<EnrolledDevice>().WithMany().HasForeignKey(x => x.DeviceId)
            .OnDelete(DeleteBehavior.Restrict);
    }

    // ---- Slice 5: offline ingestion ledger (S-E4.2) ----
    private void ConfigureOfflineIngestion(EntityTypeBuilder<OfflineIngestion> e)
    {
        ConfigureAuditable(e, "offline_ingestions", tb =>
        {
            tb.HasCheckConstraint("CK_OfflineIngestions_Status",
                "status IN ('ACCEPTED', 'REJECTED')");
            tb.HasCheckConstraint("CK_OfflineIngestions_DocumentType",
                "document_type IN ('SALE', 'RETURN', 'COUNT', 'RECEIVE_DRAFT', 'PICK_CONFIRM', 'SCAN_DEDUCT')");
        });
        e.Property(x => x.DeviceId).HasColumnName("device_id");
        e.Property(x => x.StoreId).HasColumnName("store_id");
        e.Property(x => x.TillId).HasColumnName("till_id");
        e.Property(x => x.DocumentType).HasColumnName("document_type");
        e.Property(x => x.ClientDocumentId).HasColumnName("client_document_id");
        e.Property(x => x.DeviceSequence).HasColumnName("device_sequence");
        e.Property(x => x.IdempotencyKey).HasColumnName("idempotency_key");
        e.Property(x => x.InvoiceNumber).HasColumnName("invoice_number");
        e.Property(x => x.PayloadHash).HasColumnName("payload_hash");
        e.Property(x => x.Payload).HasColumnName("payload").HasColumnType("jsonb");
        e.Property(x => x.Status).HasColumnName("status");
        e.Property(x => x.ReasonCode).HasColumnName("reason_code");
        e.Property(x => x.Reason).HasColumnName("reason");
        e.Property(x => x.ServerSaleId).HasColumnName("server_sale_id");
        e.Property(x => x.ClaimedDaySessionId).HasColumnName("claimed_day_session_id");
        e.Property(x => x.BusinessDate).HasColumnName("business_date");
        e.Property(x => x.ClientCreatedAt).HasColumnName("client_created_at");
        e.Property(x => x.PackVersionUsed).HasColumnName("pack_version_used");
        e.Property(x => x.CashierId).HasColumnName("cashier_id");
        e.Property(x => x.GrandTotal).HasColumnName("grand_total").HasColumnType("numeric(18,2)");
        e.Property(x => x.ConflictCount).HasColumnName("conflict_count");
        e.Property(x => x.Attempts).HasColumnName("attempts");
        e.Property(x => x.FirstReceivedAt).HasColumnName("first_received_at");
        e.Property(x => x.LastReceivedAt).HasColumnName("last_received_at");
        e.HasIndex(x => new { x.TenantId, x.DeviceId, x.ClientDocumentId }).IsUnique()
            .HasDatabaseName("uq_offline_ingestions_device_document");
        e.HasIndex(x => new { x.TenantId, x.DeviceId, x.DeviceSequence }).IsUnique()
            .HasDatabaseName("uq_offline_ingestions_device_sequence");
        e.HasIndex(x => new { x.DeviceId, x.Status });
        e.HasIndex(x => x.ServerSaleId);
        e.HasOne<EnrolledDevice>().WithMany().HasForeignKey(x => x.DeviceId)
            .OnDelete(DeleteBehavior.Restrict);
    }

    // ---- Slice 7: handheld tasks + label queue (S-E6.7/S-E6.8) ----
    private void ConfigureHandheldTask(EntityTypeBuilder<HandheldTask> e)
    {
        ConfigureAuditable(e, "handheld_tasks", tb =>
        {
            tb.HasCheckConstraint("CK_HandheldTasks_Type",
                "task_type IN ('RECEIVE','COUNT','PICK','DISPATCH','PRICE_CHECK','LABEL')");
            tb.HasCheckConstraint("CK_HandheldTasks_Status",
                "status IN ('OPEN','CLAIMED','COMPLETED','CANCELLED')");
        });
        e.Property(x => x.StoreId).HasColumnName("store_id");
        e.Property(x => x.DeviceId).HasColumnName("device_id");
        e.Property(x => x.OperatorId).HasColumnName("operator_id");
        e.Property(x => x.TaskType).HasColumnName("task_type");
        e.Property(x => x.Title).HasColumnName("title");
        e.Property(x => x.Reference).HasColumnName("reference");
        e.Property(x => x.Status).HasColumnName("status");
        e.Property(x => x.ExpectedLines).HasColumnName("expected_lines");
        e.Property(x => x.ScannedLines).HasColumnName("scanned_lines");
        e.Property(x => x.ScannedQty).HasColumnName("scanned_qty")
            .HasColumnType("numeric(18,4)");
        e.Property(x => x.Note).HasColumnName("note");
        e.Property(x => x.ClaimedAt).HasColumnName("claimed_at");
        e.Property(x => x.CompletedAt).HasColumnName("completed_at");
        e.HasIndex(x => new { x.StoreId, x.Status });
        e.HasIndex(x => x.DeviceId);
        e.HasIndex(x => x.OperatorId);
    }

    private void ConfigureLabelPrintJob(EntityTypeBuilder<LabelPrintJob> e)
    {
        ConfigureAuditable(e, "label_print_jobs", tb =>
        {
            tb.HasCheckConstraint("CK_LabelPrintJobs_Template",
                "template IN ('SHELF_EDGE','BATCH','GRN','CARTON','SHIPPING')");
            tb.HasCheckConstraint("CK_LabelPrintJobs_Status",
                "status IN ('QUEUED','PRINTED','FAILED')");
        });
        e.Property(x => x.StoreId).HasColumnName("store_id");
        e.Property(x => x.DeviceId).HasColumnName("device_id");
        e.Property(x => x.Template).HasColumnName("template");
        e.Property(x => x.Payload).HasColumnName("payload").HasColumnType("jsonb");
        e.Property(x => x.RenderedPayload).HasColumnName("rendered_payload");
        e.Property(x => x.Copies).HasColumnName("copies");
        e.Property(x => x.Status).HasColumnName("status");
        e.Property(x => x.FailureReason).HasColumnName("failure_reason");
        e.Property(x => x.ReprintOfJobId).HasColumnName("reprint_of_job_id");
        e.Property(x => x.RequestedBy).HasColumnName("requested_by");
        e.Property(x => x.PrintedAt).HasColumnName("printed_at");
        e.HasIndex(x => new { x.StoreId, x.Status });
        e.HasIndex(x => x.ReprintOfJobId);
    }

    // ---- Slice 6: shift / drawer / Z / invoice series / line voids ----
    private void ConfigureShiftSession(EntityTypeBuilder<ShiftSession> e)
    {
        ConfigureAuditable(e, "shift_sessions", tb => tb.HasCheckConstraint(
            "CK_ShiftSessions_Status", "status IN ('OPEN', 'CLOSED')"));
        e.Property(x => x.DaySessionId).HasColumnName("day_session_id");
        e.Property(x => x.StoreId).HasColumnName("store_id");
        e.Property(x => x.TillId).HasColumnName("till_id");
        e.Property(x => x.CashierId).HasColumnName("cashier_id");
        e.Property(x => x.Status).HasColumnName("status");
        e.Property(x => x.OpenedAt).HasColumnName("opened_at");
        e.Property(x => x.OpeningFloat).HasColumnName("opening_float").HasColumnType("numeric(18,2)");
        e.Property(x => x.ClosedAt).HasColumnName("closed_at");
        e.Property(x => x.ClosedBy).HasColumnName("closed_by");
        e.Property(x => x.HandoverCount).HasColumnName("handover_count").HasColumnType("numeric(18,2)");
        e.Property(x => x.HandoverNote).HasColumnName("handover_note");
        e.HasIndex(x => new { x.TenantId, x.TillId }).IsUnique()
            .HasFilter("status = 'OPEN'")
            .HasDatabaseName("uq_shift_sessions_one_open_per_till");
        e.HasIndex(x => new { x.DaySessionId, x.CashierId });
        e.HasOne<DaySession>().WithMany().HasForeignKey(x => x.DaySessionId)
            .OnDelete(DeleteBehavior.Restrict);
    }

    private void ConfigureCashMovement(EntityTypeBuilder<CashMovement> e)
    {
        ConfigureAuditable(e, "cash_movements", tb => tb.HasCheckConstraint(
            "CK_CashMovements_Type",
            "movement_type IN ('PAID_IN','PAID_OUT','PETTY','SUPPLIER_PAYMENT','DROP','PICKUP','SAFE_DROP','REFUND_CASH','VOID_CASH_BACK','EXCHANGE_DIFFERENCE')"));
        e.Property(x => x.DaySessionId).HasColumnName("day_session_id");
        e.Property(x => x.StoreId).HasColumnName("store_id");
        e.Property(x => x.TillId).HasColumnName("till_id");
        e.Property(x => x.ShiftId).HasColumnName("shift_id");
        e.Property(x => x.MovementType).HasColumnName("movement_type");
        e.Property(x => x.Amount).HasColumnName("amount").HasColumnType("numeric(18,2)");
        e.Property(x => x.SignedAmount).HasColumnName("signed_amount").HasColumnType("numeric(18,2)");
        e.Property(x => x.Reason).HasColumnName("reason");
        e.Property(x => x.Reference).HasColumnName("reference");
        e.Property(x => x.RecordedBy).HasColumnName("recorded_by");
        e.Property(x => x.ApprovedBy).HasColumnName("approved_by");
        e.Property(x => x.DenominationCount).HasColumnName("denomination_count").HasColumnType("jsonb");
        e.HasIndex(x => new { x.DaySessionId, x.MovementType });
        e.HasOne<DaySession>().WithMany().HasForeignKey(x => x.DaySessionId)
            .OnDelete(DeleteBehavior.Restrict);
    }

    private void ConfigureDayCloseReport(EntityTypeBuilder<DayCloseReport> e)
    {
        ConfigureAuditable(e, "day_close_reports");
        e.Property(x => x.DaySessionId).HasColumnName("day_session_id");
        e.Property(x => x.StoreId).HasColumnName("store_id");
        e.Property(x => x.TillId).HasColumnName("till_id");
        e.Property(x => x.BusinessDate).HasColumnName("business_date");
        e.Property(x => x.ZNumber).HasColumnName("z_number");
        e.Property(x => x.Snapshot).HasColumnName("snapshot").HasColumnType("jsonb");
        e.Property(x => x.ExpectedCash).HasColumnName("expected_cash").HasColumnType("numeric(18,2)");
        e.Property(x => x.ClosingCash).HasColumnName("closing_cash").HasColumnType("numeric(18,2)");
        e.Property(x => x.Variance).HasColumnName("variance").HasColumnType("numeric(18,2)");
        e.Property(x => x.ClosedBy).HasColumnName("closed_by");
        e.Property(x => x.PrintCount).HasColumnName("print_count");
        e.HasIndex(x => x.DaySessionId).IsUnique();
        e.HasIndex(x => new { x.TenantId, x.TillId, x.ZNumber }).IsUnique()
            .HasDatabaseName("uq_day_close_reports_z");
        e.HasOne<DaySession>().WithMany().HasForeignKey(x => x.DaySessionId)
            .OnDelete(DeleteBehavior.Restrict);
    }

    private void ConfigureInvoiceSeries(EntityTypeBuilder<InvoiceSeries> e)
    {
        ConfigureAuditable(e, "invoice_series");
        e.Property(x => x.StoreId).HasColumnName("store_id");
        e.Property(x => x.FinancialYear).HasColumnName("financial_year");
        e.Property(x => x.SeriesCode).HasColumnName("series_code");
        e.Property(x => x.NextSerial).HasColumnName("next_serial");
        e.HasIndex(x => new { x.TenantId, x.StoreId, x.FinancialYear, x.SeriesCode })
            .IsUnique().HasDatabaseName("uq_invoice_series_store_fy");
    }

    private void ConfigureSaleLineVoid(EntityTypeBuilder<SaleLineVoid> e)
    {
        ConfigureAuditable(e, "sale_line_voids");
        e.Property(x => x.SaleId).HasColumnName("sale_id");
        e.Property(x => x.SaleLineId).HasColumnName("sale_line_id");
        e.Property(x => x.SkuId).HasColumnName("sku_id");
        e.Property(x => x.Qty).HasColumnName("qty").HasColumnType("numeric(18,4)");
        e.Property(x => x.UnitPrice).HasColumnName("unit_price").HasColumnType("numeric(18,2)");
        e.Property(x => x.LineTotal).HasColumnName("line_total").HasColumnType("numeric(18,2)");
        e.Property(x => x.Reason).HasColumnName("reason");
        e.Property(x => x.VoidedBy).HasColumnName("voided_by");
        e.Property(x => x.ApprovedBy).HasColumnName("approved_by");
        e.HasIndex(x => x.SaleId);
        e.HasOne<Sale>().WithMany().HasForeignKey(x => x.SaleId)
            .OnDelete(DeleteBehavior.Restrict);
    }

    private void ConfigureOutbox(EntityTypeBuilder<OutboxEvent> e)
    {
        e.ToTable("outbox_events", "pos", tb => tb.HasCheckConstraint("CK_OutboxEvents_Status", "status IN ('PENDING', 'PUBLISHED', 'FAILED')"));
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
        // Mirrors 08_pos.sql: inbox CHECK ('RECEIVED', 'PROCESSED',
        // 'FAILED'), default 'RECEIVED' — the same as Identity/Catalog/
        // Procurement/Production/Inventory/Warehouse and the Shared Kernel
        // InboxEvent default.
        e.ToTable("inbox_events", "pos", tb => tb.HasCheckConstraint("CK_InboxEvents_Status", "status IN ('RECEIVED', 'PROCESSED', 'FAILED')"));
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
