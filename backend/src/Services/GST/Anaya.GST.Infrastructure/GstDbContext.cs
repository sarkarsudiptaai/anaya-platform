using Anaya.GST.Application;
using Anaya.GST.Application.Repositories;
using Anaya.GST.Domain;
using Anaya.Shared.Kernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Anaya.GST.Infrastructure;

/// <summary>
/// Maps to the existing tables created by sql/13_gst.sql. The schema is managed
/// by those SQL files (Babi runs them); this context NEVER calls EnsureCreated or
/// Migrate, and there are no EF migrations in this service.
///
/// Cross-service references (sales.invoices, procurement.supplier_invoices, and
/// whatever document an e-way bill travels with) are plain uuid columns with no
/// FK. There are NO in-service FKs in this service at all.
///
/// Every domain entity is IAuditable. NOTE: GST's Domain defines its own
/// <c>Anaya.GST.Domain.IAuditable</c> / <c>IHasTenant</c> /
/// <c>IHasCreatedAt</c> (Domain/Interfaces.cs), shadowing the Shared Kernel
/// ones — so the audit helpers here constrain on <c>Domain.IAuditable</c> etc.
/// explicitly, and this file never relies on an unqualified <c>IAuditable</c>.
/// No table has a database-generated column. Money is numeric(18,2).
/// </summary>
public sealed class GstDbContext : DbContext, IGstDbContext, IUnitOfWork
{
    private readonly ITenantProvider _tenantProvider;

    public GstDbContext(DbContextOptions<GstDbContext> options, ITenantProvider tenantProvider)
        : base(options)
    {
        _tenantProvider = tenantProvider;
    }

    public DbSet<GstFiling> GstFilings => Set<GstFiling>();
    public DbSet<EInvoice> EInvoices => Set<EInvoice>();
    public DbSet<EWayBill> EWayBills => Set<EWayBill>();
    public DbSet<GstLedgerEntry> GstLedgerEntries => Set<GstLedgerEntry>();
    public DbSet<ItcClaim> ItcClaims => Set<ItcClaim>();
    public DbSet<Reconciliation> Reconciliations => Set<Reconciliation>();
    public DbSet<OutboxEvent> OutboxEvents => Set<OutboxEvent>();
    public DbSet<InboxEvent> InboxEvents => Set<InboxEvent>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ConfigureGstFiling(modelBuilder.Entity<GstFiling>());
        ConfigureEInvoice(modelBuilder.Entity<EInvoice>());
        ConfigureEWayBill(modelBuilder.Entity<EWayBill>());
        ConfigureGstLedgerEntry(modelBuilder.Entity<GstLedgerEntry>());
        ConfigureItcClaim(modelBuilder.Entity<ItcClaim>());
        ConfigureReconciliation(modelBuilder.Entity<Reconciliation>());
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
                if (entry.Entity is Domain.IHasTenant tenant && tenant.TenantId == Guid.Empty)
                {
                    tenant.TenantId = _tenantProvider.TenantId;
                }

                if (entry.Entity is Domain.IHasCreatedAt created)
                {
                    created.CreatedAt = now;
                }

                if (entry.Entity is Domain.IAuditable auditable)
                {
                    auditable.UpdatedAt = now;
                    auditable.Version = 1;
                }
            }
            else if (entry.State == EntityState.Modified)
            {
                if (entry.Entity is Domain.IAuditable modified)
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
        where T : class, Domain.IAuditable
        => ConfigureAuditable(entity, table, null);

    private void ConfigureAuditable<T>(EntityTypeBuilder<T> entity, string table, Action<TableBuilder>? tableConfig)
        where T : class, Domain.IAuditable
    {
        entity.ToTable(table, "gst", tb => tableConfig?.Invoke(tb));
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

    private void ConfigureGstFiling(EntityTypeBuilder<GstFiling> e)
    {
        ConfigureAuditable(e, "gst_filings", tb =>
        {
            tb.HasCheckConstraint("CK_GstFilings_ReturnType", "return_type IN ('GSTR1', 'GSTR3B')");
            tb.HasCheckConstraint("CK_GstFilings_Status", "status IN ('DRAFT', 'FILED')");
        });
        e.Property(x => x.ReturnType).HasColumnName("return_type");
        e.Property(x => x.Period).HasColumnName("period");
        e.Property(x => x.Status).HasColumnName("status");
        e.Property(x => x.FiledAt).HasColumnName("filed_at");
        // DDL: (return_type, period) UNIQUE per tenant.
        e.HasIndex(x => new { x.TenantId, x.ReturnType, x.Period }).IsUnique();
        e.HasIndex(x => x.TenantId);
    }

    private void ConfigureEInvoice(EntityTypeBuilder<EInvoice> e)
    {
        ConfigureAuditable(e, "e_invoices", tb =>
            tb.HasCheckConstraint("CK_EInvoices_Status", "status IN ('GENERATED', 'CANCELLED')"));
        e.Property(x => x.InvoiceId).HasColumnName("invoice_id");
        e.Property(x => x.Irn).HasColumnName("irn");
        e.Property(x => x.AckNumber).HasColumnName("ack_number");
        e.Property(x => x.AckDate).HasColumnName("ack_date");
        e.Property(x => x.Status).HasColumnName("status");
        // DDL: irn UNIQUE per tenant (nullable — several rows may carry no IRN).
        e.HasIndex(x => new { x.TenantId, x.Irn }).IsUnique();
        e.HasIndex(x => x.TenantId);
        e.HasIndex(x => x.InvoiceId);
    }

    private void ConfigureEWayBill(EntityTypeBuilder<EWayBill> e)
    {
        ConfigureAuditable(e, "e_way_bills", tb =>
            tb.HasCheckConstraint("CK_EWayBills_Status", "status IN ('ACTIVE', 'EXPIRED', 'CANCELLED')"));
        e.Property(x => x.DocumentType).HasColumnName("document_type");
        e.Property(x => x.DocumentId).HasColumnName("document_id");
        e.Property(x => x.EwbNumber).HasColumnName("ewb_number");
        e.Property(x => x.ValidFrom).HasColumnName("valid_from");
        e.Property(x => x.ValidTo).HasColumnName("valid_to");
        e.Property(x => x.Status).HasColumnName("status");
        // DDL: ewb_number UNIQUE per tenant (nullable — several rows may carry none).
        e.HasIndex(x => new { x.TenantId, x.EwbNumber }).IsUnique();
        e.HasIndex(x => x.TenantId);
        e.HasIndex(x => x.DocumentId);
    }

    private void ConfigureGstLedgerEntry(EntityTypeBuilder<GstLedgerEntry> e)
    {
        ConfigureAuditable(e, "gst_ledger_entries");
        e.Property(x => x.DocumentId).HasColumnName("document_id");
        e.Property(x => x.DocumentType).HasColumnName("document_type");
        e.Property(x => x.Cgst).HasColumnName("cgst").HasColumnType("numeric(18,2)");
        e.Property(x => x.Sgst).HasColumnName("sgst").HasColumnType("numeric(18,2)");
        e.Property(x => x.Igst).HasColumnName("igst").HasColumnType("numeric(18,2)");
        e.Property(x => x.ItcClaimed).HasColumnName("itc_claimed").HasColumnType("numeric(18,2)");
        e.Property(x => x.Period).HasColumnName("period");
        e.HasIndex(x => x.TenantId);
        e.HasIndex(x => x.DocumentId);
    }

    private void ConfigureItcClaim(EntityTypeBuilder<ItcClaim> e)
    {
        ConfigureAuditable(e, "itc_claims", tb =>
            tb.HasCheckConstraint("CK_ItcClaims_Status", "status IN ('CLAIMED', 'REVERSED')"));
        e.Property(x => x.SupplierInvoiceId).HasColumnName("supplier_invoice_id");
        e.Property(x => x.ItcAmount).HasColumnName("itc_amount").HasColumnType("numeric(18,2)");
        e.Property(x => x.Status).HasColumnName("status");
        e.HasIndex(x => x.TenantId);
        e.HasIndex(x => x.SupplierInvoiceId);
    }

    private void ConfigureReconciliation(EntityTypeBuilder<Reconciliation> e)
    {
        ConfigureAuditable(e, "reconciliations", tb =>
        {
            tb.HasCheckConstraint("CK_Reconciliations_ReconType", "recon_type IN ('BANK', 'GST', 'STOCK')");
            tb.HasCheckConstraint("CK_Reconciliations_Status", "status IN ('OPEN', 'MATCHED', 'DIFFERENCE')");
        });
        e.Property(x => x.ReconType).HasColumnName("recon_type");
        e.Property(x => x.Period).HasColumnName("period");
        e.Property(x => x.Status).HasColumnName("status");
        e.Property(x => x.DifferenceAmount).HasColumnName("difference_amount").HasColumnType("numeric(18,2)");
        e.Property(x => x.ResolvedBy).HasColumnName("resolved_by");
        e.HasIndex(x => x.TenantId);
    }

    private void ConfigureOutbox(EntityTypeBuilder<OutboxEvent> e)
    {
        e.ToTable("outbox_events", "gst", tb => tb.HasCheckConstraint("CK_OutboxEvents_Status", "status IN ('PENDING', 'PUBLISHED', 'FAILED')"));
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
        // Mirrors 13_gst.sql: the CHECK is in the DDL
        // ('RECEIVED', 'PROCESSED', 'FAILED'), no DEFAULT on status — the
        // Shared Kernel InboxEvent default 'RECEIVED' applies on insert.
        e.ToTable("inbox_events", "gst", tb => tb.HasCheckConstraint("CK_InboxEvents_Status", "status IN ('RECEIVED', 'PROCESSED', 'FAILED')"));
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
