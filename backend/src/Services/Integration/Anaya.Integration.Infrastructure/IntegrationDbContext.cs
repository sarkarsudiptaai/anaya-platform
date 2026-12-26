using Anaya.Integration.Application;
using Anaya.Integration.Application.Repositories;
using Anaya.Integration.Domain;
using Anaya.Shared.Kernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Anaya.Integration.Infrastructure;

/// <summary>
/// Maps to the existing tables created by sql/16_integration.sql. The schema is managed
/// by those SQL files (Babi runs them); this context NEVER calls EnsureCreated or
/// Migrate, and there are no EF migrations in this service.
///
/// Cross-service references are plain uuid columns with no FK. The in-service FKs are
/// integration_configs.external_system_id → external_systems(id),
/// webhooks.external_system_id → external_systems(id) and
/// webhook_deliveries.webhook_id → webhooks(id), all Restrict — configs, webhook
/// subscriptions and delivery attempts are history and must never disappear with
/// their parent.
///
/// All six domain entities are IAuditable (their tables all carry updated_at /
/// version). NOTE: Integration's Domain defines its own
/// <c>Anaya.Integration.Domain.IAuditable</c> / <c>IHasTenant</c> /
/// <c>IHasCreatedAt</c> (Domain/Interfaces.cs), shadowing the Shared Kernel
/// ones — so the audit helpers here constrain on <c>Domain.IAuditable</c> etc.
/// explicitly, and this file never relies on an unqualified <c>IAuditable</c>.
/// No table has a database-generated column. Money is numeric(18,2).
/// Payloads are jsonb and are stored as strings — the Domain never parses JSON.
/// Secrets are stored as secret references only, never as raw secret values
/// (sql/16 header) — this service never writes a raw secret anywhere.
/// </summary>
public sealed class IntegrationDbContext : DbContext, IIntegrationDbContext, IUnitOfWork
{
    private readonly ITenantProvider _tenantProvider;

    public IntegrationDbContext(DbContextOptions<IntegrationDbContext> options, ITenantProvider tenantProvider)
        : base(options)
    {
        _tenantProvider = tenantProvider;
    }

    public DbSet<ExternalSystem> ExternalSystems => Set<ExternalSystem>();
    public DbSet<IntegrationConfig> IntegrationConfigs => Set<IntegrationConfig>();
    public DbSet<Webhook> Webhooks => Set<Webhook>();
    public DbSet<WebhookDelivery> WebhookDeliveries => Set<WebhookDelivery>();
    public DbSet<ImportJob> ImportJobs => Set<ImportJob>();
    public DbSet<ExportJob> ExportJobs => Set<ExportJob>();
    public DbSet<WebhookDeliveryAttempt> WebhookDeliveryAttempts => Set<WebhookDeliveryAttempt>();
    public DbSet<ImportJobRow> ImportJobRows => Set<ImportJobRow>();
    public DbSet<OutboxEvent> OutboxEvents => Set<OutboxEvent>();
    public DbSet<InboxEvent> InboxEvents => Set<InboxEvent>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ConfigureExternalSystem(modelBuilder.Entity<ExternalSystem>());
        ConfigureIntegrationConfig(modelBuilder.Entity<IntegrationConfig>());
        ConfigureWebhook(modelBuilder.Entity<Webhook>());
        ConfigureWebhookDelivery(modelBuilder.Entity<WebhookDelivery>());
        ConfigureImportJob(modelBuilder.Entity<ImportJob>());
        ConfigureExportJob(modelBuilder.Entity<ExportJob>());
        ConfigureAttempt(modelBuilder.Entity<WebhookDeliveryAttempt>());
        ConfigureImportRow(modelBuilder.Entity<ImportJobRow>());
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
        entity.ToTable(table, "integration", tb => tableConfig?.Invoke(tb));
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

    private void ConfigureExternalSystem(EntityTypeBuilder<ExternalSystem> e)
    {
        ConfigureAuditable(e, "external_systems", tb =>
        {
            tb.HasCheckConstraint("CK_ExternalSystems_SystemType", "system_type IN ('PAYMENT', 'MARKETPLACE', 'LOGISTICS', 'EINVOICE', 'BANK', 'SSO', 'IMPORT_EXPORT')");
            tb.HasCheckConstraint("CK_ExternalSystems_Status", "status IN ('ACTIVE', 'INACTIVE')");
        });
        e.Property(x => x.Code).HasColumnName("code");
        e.Property(x => x.Name).HasColumnName("name");
        e.Property(x => x.SystemType).HasColumnName("system_type");
        e.Property(x => x.BaseUrl).HasColumnName("base_url");
        e.Property(x => x.Status).HasColumnName("status");
        // DDL: (tenant_id, code) UNIQUE.
        e.HasIndex(x => new { x.TenantId, x.Code }).IsUnique();
        e.HasIndex(x => x.TenantId);
    }

    private void ConfigureIntegrationConfig(EntityTypeBuilder<IntegrationConfig> e)
    {
        ConfigureAuditable(e, "integration_configs");
        e.Property(x => x.ExternalSystemId).HasColumnName("external_system_id");
        e.Property(x => x.ConfigKey).HasColumnName("config_key");
        e.Property(x => x.ConfigValue).HasColumnName("config_value");
        e.Property(x => x.IsSecret).HasColumnName("is_secret");
        // The one in-service FK for configs: a config belongs to its system.
        // Restrict — config (a secret reference, never a raw secret) must never
        // disappear with its system.
        e.HasOne<ExternalSystem>()
            .WithMany()
            .HasForeignKey(x => x.ExternalSystemId)
            .OnDelete(DeleteBehavior.Restrict);
        // DDL: (tenant_id, external_system_id, config_key) UNIQUE.
        e.HasIndex(x => new { x.TenantId, x.ExternalSystemId, x.ConfigKey }).IsUnique();
        e.HasIndex(x => x.TenantId);
        e.HasIndex(x => x.ExternalSystemId);
    }

    private void ConfigureWebhook(EntityTypeBuilder<Webhook> e)
    {
        ConfigureAuditable(e, "webhooks", tb =>
            tb.HasCheckConstraint("CK_Webhooks_Status", "status IN ('ACTIVE', 'INACTIVE')"));
        e.Property(x => x.ExternalSystemId).HasColumnName("external_system_id");
        e.Property(x => x.EventType).HasColumnName("event_type");
        e.Property(x => x.TargetUrl).HasColumnName("target_url");
        e.Property(x => x.Status).HasColumnName("status");
        e.Property(x => x.PayloadVersion).HasColumnName("payload_version");
        // A webhook subscription belongs to its system. Restrict — a
        // subscription must never disappear with its system.
        e.HasOne<ExternalSystem>()
            .WithMany()
            .HasForeignKey(x => x.ExternalSystemId)
            .OnDelete(DeleteBehavior.Restrict);
        e.HasIndex(x => x.TenantId);
        e.HasIndex(x => x.ExternalSystemId);
    }

    private void ConfigureWebhookDelivery(EntityTypeBuilder<WebhookDelivery> e)
    {
        ConfigureAuditable(e, "webhook_deliveries", tb =>
            tb.HasCheckConstraint("CK_WebhookDeliveries_Status", "status IN ('PENDING', 'DELIVERED', 'FAILED', 'RETRYING', 'DEAD_LETTER')"));
        e.Property(x => x.WebhookId).HasColumnName("webhook_id");
        e.Property(x => x.Payload).HasColumnName("payload").HasColumnType("jsonb");
        e.Property(x => x.Status).HasColumnName("status");
        e.Property(x => x.Attempts).HasColumnName("attempts");
        e.Property(x => x.LastError).HasColumnName("last_error");
        e.Property(x => x.DeliveredAt).HasColumnName("delivered_at");
        e.Property(x => x.EventType).HasColumnName("event_type");
        e.Property(x => x.SourceEventId).HasColumnName("source_event_id");
        e.Property(x => x.PayloadVersion).HasColumnName("payload_version");
        e.Property(x => x.NextAttemptAt).HasColumnName("next_attempt_at");
        e.Property(x => x.ResponseStatusCode).HasColumnName("response_status_code");
        e.Property(x => x.Signature).HasColumnName("signature");
        e.Property(x => x.DeadLetteredAt).HasColumnName("dead_lettered_at");
        e.Property(x => x.ReplayCount).HasColumnName("replay_count");
        e.HasIndex(x => new { x.WebhookId, x.SourceEventId });
        // A delivery attempt belongs to its webhook. Restrict — delivery
        // history must never disappear with its subscription.
        e.HasOne<Webhook>()
            .WithMany()
            .HasForeignKey(x => x.WebhookId)
            .OnDelete(DeleteBehavior.Restrict);
        e.HasIndex(x => x.TenantId);
        e.HasIndex(x => x.WebhookId);
        e.HasIndex(x => x.Status);
    }

    private void ConfigureImportJob(EntityTypeBuilder<ImportJob> e)
    {
        ConfigureAuditable(e, "import_jobs", tb =>
            tb.HasCheckConstraint("CK_ImportJobs_Status", "status IN ('PENDING', 'RUNNING', 'COMPLETED', 'FAILED')"));
        e.Property(x => x.Source).HasColumnName("source");
        e.Property(x => x.EntityType).HasColumnName("entity_type");
        e.Property(x => x.Status).HasColumnName("status");
        e.Property(x => x.TotalRows).HasColumnName("total_rows");
        e.Property(x => x.ProcessedRows).HasColumnName("processed_rows");
        e.Property(x => x.FailedRows).HasColumnName("failed_rows");
        e.Property(x => x.MappingJson).HasColumnName("mapping_json").HasColumnType("jsonb");
        e.Property(x => x.CommitPolicy).HasColumnName("commit_policy");
        e.Property(x => x.DryRun).HasColumnName("dry_run");
        e.Property(x => x.ValidationReportJson).HasColumnName("validation_report_json").HasColumnType("jsonb");
        e.Property(x => x.CommittedRows).HasColumnName("committed_rows");
        e.HasIndex(x => x.TenantId);
    }

    private void ConfigureExportJob(EntityTypeBuilder<ExportJob> e)
    {
        ConfigureAuditable(e, "export_jobs", tb =>
            tb.HasCheckConstraint("CK_ExportJobs_Status", "status IN ('PENDING', 'RUNNING', 'COMPLETED', 'FAILED')"));
        e.Property(x => x.EntityType).HasColumnName("entity_type");
        e.Property(x => x.Status).HasColumnName("status");
        e.Property(x => x.FileLocation).HasColumnName("file_location");
        e.Property(x => x.Format).HasColumnName("format");
        e.Property(x => x.ContentHash).HasColumnName("content_hash");
        e.Property(x => x.ScheduleCron).HasColumnName("schedule_cron");
        e.Property(x => x.NextRunAt).HasColumnName("next_run_at");
        e.Property(x => x.RowCount).HasColumnName("row_count");
        e.HasIndex(x => x.TenantId);
    }

    private void ConfigureAttempt(EntityTypeBuilder<WebhookDeliveryAttempt> e)
    {
        ConfigureAuditable(e, "webhook_delivery_attempts", tb =>
            tb.HasCheckConstraint("CK_Attempts_Outcome", "outcome IN ('DELIVERED', 'FAILED', 'NOT_CONFIGURED')"));
        e.Property(x => x.WebhookDeliveryId).HasColumnName("webhook_delivery_id");
        e.Property(x => x.AttemptNumber).HasColumnName("attempt_number");
        e.Property(x => x.Outcome).HasColumnName("outcome");
        e.Property(x => x.ResponseStatusCode).HasColumnName("response_status_code");
        e.Property(x => x.Error).HasColumnName("error");
        e.Property(x => x.Signature).HasColumnName("signature");
        e.Property(x => x.AttemptedAt).HasColumnName("attempted_at");
        e.HasOne<WebhookDelivery>().WithMany()
            .HasForeignKey(x => x.WebhookDeliveryId)
            .OnDelete(DeleteBehavior.Restrict);
        e.HasIndex(x => x.WebhookDeliveryId);
    }

    private void ConfigureImportRow(EntityTypeBuilder<ImportJobRow> e)
    {
        ConfigureAuditable(e, "import_job_rows", tb =>
            tb.HasCheckConstraint("CK_ImportRows_Status", "status IN ('COMMITTED', 'REJECTED', 'DRY_RUN_VALID', 'APPLIED', 'APPLY_FAILED')"));
        e.Property(x => x.ImportJobId).HasColumnName("import_job_id");
        e.Property(x => x.RowNumber).HasColumnName("row_number");
        e.Property(x => x.RowJson).HasColumnName("row_json").HasColumnType("jsonb");
        e.Property(x => x.Status).HasColumnName("status");
        e.Property(x => x.Error).HasColumnName("error");
        e.HasOne<ImportJob>().WithMany()
            .HasForeignKey(x => x.ImportJobId)
            .OnDelete(DeleteBehavior.Restrict);
        e.HasIndex(x => x.ImportJobId);
    }

    private void ConfigureOutbox(EntityTypeBuilder<OutboxEvent> e)
    {
        e.ToTable("outbox_events", "integration", tb => tb.HasCheckConstraint("CK_OutboxEvents_Status", "status IN ('PENDING', 'PUBLISHED', 'FAILED')"));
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
        // Mirrors 16_integration.sql: the CHECK is in the DDL
        // ('RECEIVED', 'PROCESSED', 'FAILED'), no DEFAULT on status — the
        // Shared Kernel InboxEvent default 'RECEIVED' applies on insert.
        e.ToTable("inbox_events", "integration", tb => tb.HasCheckConstraint("CK_InboxEvents_Status", "status IN ('RECEIVED', 'PROCESSED', 'FAILED')"));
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
