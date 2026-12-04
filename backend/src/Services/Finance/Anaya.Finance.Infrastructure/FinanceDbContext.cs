using Anaya.Finance.Application;
using Anaya.Finance.Application.Repositories;
using Anaya.Finance.Domain;
using Anaya.Shared.Kernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Anaya.Finance.Infrastructure;

/// <summary>
/// Maps to the existing tables created by sql/12_finance.sql. The schema is managed
/// by those SQL files (Babi runs them); this context NEVER calls EnsureCreated or
/// Migrate, and there are no EF migrations in this service.
///
/// Cross-service references (procurement.suppliers / supplier_invoices,
/// sales.b2b_customers / b2b_orders, pos.sales) are plain uuid columns with no
/// FK. The in-service FKs are gl_accounts ← gl_accounts (parent), journal_lines
/// ← journal_entries / gl_accounts, payments ← payables / receivables.
///
/// Every domain entity is IAuditable. NOTE: Finance's Domain defines its own
/// <c>Anaya.Finance.Domain.IAuditable</c> / <c>IHasTenant</c> /
/// <c>IHasCreatedAt</c> (Domain/Interfaces.cs), shadowing the Shared Kernel
/// ones — so the audit helpers here constrain on <c>Domain.IAuditable</c> etc.
/// explicitly, and this file never relies on an unqualified <c>IAuditable</c>.
/// No table has a database-generated column. DateOnly maps to the SQL date
/// columns (entry_date, due_date, settlement_date) via Npgsql's default mapping.
/// </summary>
public sealed class FinanceDbContext : DbContext, IFinanceDbContext, IUnitOfWork
{
    private readonly ITenantProvider _tenantProvider;

    public FinanceDbContext(DbContextOptions<FinanceDbContext> options, ITenantProvider tenantProvider)
        : base(options)
    {
        _tenantProvider = tenantProvider;
    }

    public DbSet<GlAccount> GlAccounts => Set<GlAccount>();
    public DbSet<JournalEntry> JournalEntries => Set<JournalEntry>();
    public DbSet<JournalLine> JournalLines => Set<JournalLine>();
    public DbSet<Payable> Payables => Set<Payable>();
    public DbSet<Receivable> Receivables => Set<Receivable>();
    public DbSet<Payment> Payments => Set<Payment>();
    public DbSet<Settlement> Settlements => Set<Settlement>();
    public DbSet<BankAccount> BankAccounts => Set<BankAccount>();
    public DbSet<Budget> Budgets => Set<Budget>();
    public DbSet<OutboxEvent> OutboxEvents => Set<OutboxEvent>();
    public DbSet<InboxEvent> InboxEvents => Set<InboxEvent>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ConfigureGlAccount(modelBuilder.Entity<GlAccount>());
        ConfigureJournalEntry(modelBuilder.Entity<JournalEntry>());
        ConfigureJournalLine(modelBuilder.Entity<JournalLine>());
        ConfigurePayable(modelBuilder.Entity<Payable>());
        ConfigureReceivable(modelBuilder.Entity<Receivable>());
        ConfigurePayment(modelBuilder.Entity<Payment>());
        ConfigureSettlement(modelBuilder.Entity<Settlement>());
        ConfigureBankAccount(modelBuilder.Entity<BankAccount>());
        ConfigureBudget(modelBuilder.Entity<Budget>());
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
        entity.ToTable(table, "finance", tb => tableConfig?.Invoke(tb));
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

    private void ConfigureGlAccount(EntityTypeBuilder<GlAccount> e)
    {
        ConfigureAuditable(e, "gl_accounts", tb =>
        {
            tb.HasCheckConstraint("CK_GlAccounts_AccountType",
                "account_type IN ('ASSET', 'LIABILITY', 'EQUITY', 'REVENUE', 'EXPENSE')");
            tb.HasCheckConstraint("CK_GlAccounts_Status", "status IN ('ACTIVE', 'INACTIVE')");
        });
        e.Property(x => x.Code).HasColumnName("code");
        e.Property(x => x.Name).HasColumnName("name");
        e.Property(x => x.AccountType).HasColumnName("account_type");
        e.Property(x => x.ParentId).HasColumnName("parent_id");
        e.Property(x => x.Status).HasColumnName("status");
        // DDL: code is UNIQUE per tenant (not globally).
        e.HasIndex(x => new { x.TenantId, x.Code }).IsUnique();
        e.HasOne<GlAccount>()
            .WithMany()
            .HasForeignKey(x => x.ParentId)
            .OnDelete(DeleteBehavior.Restrict);
        e.HasIndex(x => x.TenantId);
        e.HasIndex(x => x.ParentId);
    }

    private void ConfigureJournalEntry(EntityTypeBuilder<JournalEntry> e)
    {
        ConfigureAuditable(e, "journal_entries", tb =>
            tb.HasCheckConstraint("CK_JournalEntries_Status", "status IN ('DRAFT', 'POSTED', 'REVERSED')"));
        e.Property(x => x.EntryNumber).HasColumnName("entry_number");
        e.Property(x => x.EntryDate).HasColumnName("entry_date");
        e.Property(x => x.SourceType).HasColumnName("source_type");
        e.Property(x => x.SourceId).HasColumnName("source_id");
        e.Property(x => x.Status).HasColumnName("status");
        e.Property(x => x.Narration).HasColumnName("narration");
        e.Property(x => x.IdempotencyKey).HasColumnName("idempotency_key");
        // DDL: entry_number UNIQUE per tenant; idempotency_key globally UNIQUE.
        e.HasIndex(x => new { x.TenantId, x.EntryNumber }).IsUnique();
        e.HasIndex(x => x.IdempotencyKey).IsUnique();
        e.HasIndex(x => x.TenantId);
        e.HasIndex(x => x.SourceId);
    }

    /// <summary>
    /// Debit/credit lines: a line is never both (DDL CHECK debit = 0 OR credit = 0).
    /// Money numeric(18,2); the balance rule (Σ debit = Σ credit) lives in the
    /// journal-entry handlers, not in the mapping.
    /// </summary>
    private void ConfigureJournalLine(EntityTypeBuilder<JournalLine> e)
    {
        ConfigureAuditable(e, "journal_lines", tb =>
            tb.HasCheckConstraint("CK_JournalLines_DebitOrCredit", "debit = 0 OR credit = 0"));
        e.Property(x => x.JournalEntryId).HasColumnName("journal_entry_id");
        e.Property(x => x.GlAccountId).HasColumnName("gl_account_id");
        e.Property(x => x.Debit).HasColumnName("debit").HasColumnType("numeric(18,2)");
        e.Property(x => x.Credit).HasColumnName("credit").HasColumnType("numeric(18,2)");
        e.HasOne<JournalEntry>()
            .WithMany()
            .HasForeignKey(x => x.JournalEntryId)
            .OnDelete(DeleteBehavior.Restrict);
        e.HasOne<GlAccount>()
            .WithMany()
            .HasForeignKey(x => x.GlAccountId)
            .OnDelete(DeleteBehavior.Restrict);
        e.HasIndex(x => x.JournalEntryId);
        e.HasIndex(x => x.GlAccountId);
        e.HasIndex(x => x.TenantId);
    }

    private void ConfigurePayable(EntityTypeBuilder<Payable> e)
    {
        ConfigureAuditable(e, "payables", tb =>
            tb.HasCheckConstraint("CK_Payables_Status", "status IN ('OPEN', 'PARTIAL', 'PAID', 'OVERDUE')"));
        e.Property(x => x.SupplierId).HasColumnName("supplier_id");
        e.Property(x => x.InvoiceId).HasColumnName("invoice_id");
        e.Property(x => x.Amount).HasColumnName("amount").HasColumnType("numeric(18,2)");
        e.Property(x => x.DueDate).HasColumnName("due_date");
        e.Property(x => x.Status).HasColumnName("status");
        e.HasIndex(x => x.TenantId);
        e.HasIndex(x => x.SupplierId);
        e.HasIndex(x => x.InvoiceId);
    }

    private void ConfigureReceivable(EntityTypeBuilder<Receivable> e)
    {
        ConfigureAuditable(e, "receivables", tb =>
            tb.HasCheckConstraint("CK_Receivables_Status", "status IN ('OPEN', 'PARTIAL', 'PAID', 'OVERDUE')"));
        e.Property(x => x.B2bCustomerId).HasColumnName("b2b_customer_id");
        e.Property(x => x.OrderId).HasColumnName("order_id");
        e.Property(x => x.Amount).HasColumnName("amount").HasColumnType("numeric(18,2)");
        e.Property(x => x.DueDate).HasColumnName("due_date");
        e.Property(x => x.Status).HasColumnName("status");
        e.HasIndex(x => x.TenantId);
        e.HasIndex(x => x.B2bCustomerId);
        e.HasIndex(x => x.OrderId);
    }

    /// <summary>
    /// A payment is against one payable or one receivable (DDL CHECK:
    /// payable_id IS NOT NULL OR receivable_id IS NOT NULL). Both ids are
    /// nullable in the entity; the other side is a plain uuid, not an FK.
    /// </summary>
    private void ConfigurePayment(EntityTypeBuilder<Payment> e)
    {
        ConfigureAuditable(e, "payments", tb =>
        {
            tb.HasCheckConstraint("CK_Payments_Method", "method IN ('CASH', 'BANK', 'UPI', 'CARD')");
            tb.HasCheckConstraint("CK_Payments_PayableOrReceivable",
                "payable_id IS NOT NULL OR receivable_id IS NOT NULL");
        });
        e.Property(x => x.PayableId).HasColumnName("payable_id");
        e.Property(x => x.ReceivableId).HasColumnName("receivable_id");
        e.Property(x => x.Amount).HasColumnName("amount").HasColumnType("numeric(18,2)");
        e.Property(x => x.Method).HasColumnName("method");
        e.Property(x => x.PaidAt).HasColumnName("paid_at");
        e.Property(x => x.Reference).HasColumnName("reference");
        e.HasOne<Payable>()
            .WithMany()
            .HasForeignKey(x => x.PayableId)
            .OnDelete(DeleteBehavior.Restrict);
        e.HasOne<Receivable>()
            .WithMany()
            .HasForeignKey(x => x.ReceivableId)
            .OnDelete(DeleteBehavior.Restrict);
        e.HasIndex(x => x.TenantId);
        e.HasIndex(x => x.PayableId);
        e.HasIndex(x => x.ReceivableId);
    }

    private void ConfigureSettlement(EntityTypeBuilder<Settlement> e)
    {
        ConfigureAuditable(e, "settlements", tb =>
            tb.HasCheckConstraint("CK_Settlements_Status", "status IN ('DRAFT', 'COMPLETED', 'FAILED')"));
        e.Property(x => x.SettlementDate).HasColumnName("settlement_date");
        e.Property(x => x.Method).HasColumnName("method");
        e.Property(x => x.Amount).HasColumnName("amount").HasColumnType("numeric(18,2)");
        e.Property(x => x.Status).HasColumnName("status");
        e.Property(x => x.Reconciled).HasColumnName("reconciled");
        e.HasIndex(x => x.TenantId);
    }

    private void ConfigureBankAccount(EntityTypeBuilder<BankAccount> e)
    {
        ConfigureAuditable(e, "bank_accounts", tb =>
            tb.HasCheckConstraint("CK_BankAccounts_Status", "status IN ('ACTIVE', 'INACTIVE')"));
        e.Property(x => x.BankName).HasColumnName("bank_name");
        e.Property(x => x.AccountNumberMasked).HasColumnName("account_number_masked");
        e.Property(x => x.Ifsc).HasColumnName("ifsc");
        e.Property(x => x.Status).HasColumnName("status");
        e.HasIndex(x => x.TenantId);
    }

    private void ConfigureBudget(EntityTypeBuilder<Budget> e)
    {
        ConfigureAuditable(e, "budgets", tb =>
            tb.HasCheckConstraint("CK_Budgets_Status", "status IN ('DRAFT', 'APPROVED')"));
        e.Property(x => x.FiscalYear).HasColumnName("fiscal_year");
        e.Property(x => x.Module).HasColumnName("module");
        e.Property(x => x.Amount).HasColumnName("amount").HasColumnType("numeric(18,2)");
        e.Property(x => x.Status).HasColumnName("status");
        e.HasIndex(x => x.TenantId);
    }

    private void ConfigureOutbox(EntityTypeBuilder<OutboxEvent> e)
    {
        e.ToTable("outbox_events", "finance", tb => tb.HasCheckConstraint("CK_OutboxEvents_Status", "status IN ('PENDING', 'PUBLISHED', 'FAILED')"));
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
        // Mirrors 12_finance.sql: the CHECK is in the DDL
        // ('RECEIVED', 'PROCESSED', 'FAILED'), no DEFAULT on status — the
        // Shared Kernel InboxEvent default 'RECEIVED' applies on insert.
        e.ToTable("inbox_events", "finance", tb => tb.HasCheckConstraint("CK_InboxEvents_Status", "status IN ('RECEIVED', 'PROCESSED', 'FAILED')"));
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
