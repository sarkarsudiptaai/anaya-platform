using Anaya.Exceptions.Application;
using Anaya.Exceptions.Application.Repositories;
using Anaya.Exceptions.Domain;
using Anaya.Shared.Kernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Anaya.Exceptions.Infrastructure;

/// <summary>
/// Maps to the existing tables created by sql/15_exceptions.sql. The schema is managed
/// by those SQL files (Babi runs them); this context NEVER calls EnsureCreated or
/// Migrate, and there are no EF migrations in this service.
///
/// Cross-service references (the entity an anomaly or recommendation points at,
/// the source sale/order/failure a case was opened from) are plain uuid columns
/// with no FK. The in-service FKs are case_notes.case_id → exception_cases(id)
/// and ai_approvals.recommendation_id → ai_recommendations(id), both Restrict —
/// notes and approval decisions are history and must never disappear with
/// their parent.
///
/// Every domain entity is IAuditable except CaseNote and AuditEvent, which are
/// append-only (IHasTenant + IHasCreatedAt only — their tables have no
/// updated_at / version columns) and use ConfigureAppendOnly (the Customer
/// LoyaltyTransaction pattern). NOTE: Exceptions' Domain defines its own
/// <c>Anaya.Exceptions.Domain.IAuditable</c> / <c>IHasTenant</c> /
/// <c>IHasCreatedAt</c> (Domain/Interfaces.cs), shadowing the Shared Kernel
/// ones — so the audit helpers here constrain on <c>Domain.IAuditable</c> etc.
/// explicitly, and this file never relies on an unqualified <c>IAuditable</c>.
/// No table has a database-generated column. Money is numeric(18,2),
/// quantities numeric(18,4), confidence numeric(5,2). Payloads are jsonb and
/// are stored as strings — the Domain never parses JSON.
/// </summary>
public sealed class ExceptionsDbContext : DbContext, IExceptionsDbContext, IUnitOfWork
{
    private readonly ITenantProvider _tenantProvider;

    public ExceptionsDbContext(DbContextOptions<ExceptionsDbContext> options, ITenantProvider tenantProvider)
        : base(options)
    {
        _tenantProvider = tenantProvider;
    }

    public DbSet<AnomalyEvent> AnomalyEvents => Set<AnomalyEvent>();
    public DbSet<ExceptionCase> ExceptionCases => Set<ExceptionCase>();
    public DbSet<CaseNote> CaseNotes => Set<CaseNote>();
    public DbSet<AiRecommendation> AiRecommendations => Set<AiRecommendation>();
    public DbSet<AiApproval> AiApprovals => Set<AiApproval>();
    public DbSet<AuditEvent> AuditEvents => Set<AuditEvent>();
    public DbSet<DetectionRule> DetectionRules => Set<DetectionRule>();
    public DbSet<RecommendationExecution> RecommendationExecutions => Set<RecommendationExecution>();
    public DbSet<AuditChainEntry> AuditChainEntries => Set<AuditChainEntry>();
    public DbSet<OutboxEvent> OutboxEvents => Set<OutboxEvent>();
    public DbSet<InboxEvent> InboxEvents => Set<InboxEvent>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ConfigureAnomalyEvent(modelBuilder.Entity<AnomalyEvent>());
        ConfigureExceptionCase(modelBuilder.Entity<ExceptionCase>());
        ConfigureCaseNote(modelBuilder.Entity<CaseNote>());
        ConfigureAiRecommendation(modelBuilder.Entity<AiRecommendation>());
        ConfigureAiApproval(modelBuilder.Entity<AiApproval>());
        ConfigureAuditEvent(modelBuilder.Entity<AuditEvent>());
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
        entity.ToTable(table, "exceptions", tb => tableConfig?.Invoke(tb));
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
        where T : class, Domain.IHasTenant, Domain.IHasCreatedAt
        => ConfigureAppendOnly(entity, table, null);

    private void ConfigureAppendOnly<T>(EntityTypeBuilder<T> entity, string table, Action<TableBuilder>? tableConfig)
        where T : class, Domain.IHasTenant, Domain.IHasCreatedAt
    {
        entity.ToTable(table, "exceptions", tb => tableConfig?.Invoke(tb));
        entity.HasKey("Id");
        entity.Property<Guid>("Id").HasColumnName("id").HasDefaultValueSql("gen_random_uuid()");
        entity.Property(e => e.TenantId).HasColumnName("tenant_id");
        entity.Property(e => e.CreatedAt).HasColumnName("created_at");
        entity.HasQueryFilter(e => e.TenantId == _tenantProvider.TenantId);
    }

    private void ConfigureAnomalyEvent(EntityTypeBuilder<AnomalyEvent> e)
    {
        ConfigureAuditable(e, "anomaly_events", tb =>
        {
            tb.HasCheckConstraint("CK_AnomalyEvents_Severity", "severity IN ('LOW', 'MEDIUM', 'HIGH', 'CRITICAL')");
            tb.HasCheckConstraint("CK_AnomalyEvents_Status", "status IN ('OPEN', 'INVESTIGATING', 'RESOLVED', 'DISMISSED')");
        });
        e.Property(x => x.RuleCode).HasColumnName("rule_code");
        e.Property(x => x.EntityType).HasColumnName("entity_type");
        e.Property(x => x.EntityId).HasColumnName("entity_id");
        e.Property(x => x.Severity).HasColumnName("severity");
        e.Property(x => x.Payload).HasColumnName("payload").HasColumnType("jsonb");
        e.Property(x => x.Status).HasColumnName("status");
        e.Property(x => x.DetectedAt).HasColumnName("detected_at");
        e.HasIndex(x => x.TenantId);
        e.HasIndex(x => x.RuleCode);
        e.HasIndex(x => x.EntityId);
    }

    private void ConfigureExceptionCase(EntityTypeBuilder<ExceptionCase> e)
    {
        ConfigureAuditable(e, "exception_cases", tb =>
            tb.HasCheckConstraint("CK_ExceptionCases_Status", "status IN ('OPEN', 'INVESTIGATING', 'RESOLVED', 'CLOSED')"));
        e.Property(x => x.CaseNumber).HasColumnName("case_number");
        e.Property(x => x.SourceType).HasColumnName("source_type");
        e.Property(x => x.SourceId).HasColumnName("source_id");
        e.Property(x => x.Title).HasColumnName("title");
        e.Property(x => x.Status).HasColumnName("status");
        e.Property(x => x.AssignedTo).HasColumnName("assigned_to");
        e.Property(x => x.OpenedAt).HasColumnName("opened_at");
        e.Property(x => x.ClosedAt).HasColumnName("closed_at");
        e.Property(x => x.Severity).HasColumnName("severity");
        e.Property(x => x.RuleCode).HasColumnName("rule_code");
        e.Property(x => x.CorrelationKey).HasColumnName("correlation_key");
        e.Property(x => x.SlaDueAt).HasColumnName("sla_due_at");
        e.Property(x => x.EscalationLevel).HasColumnName("escalation_level");
        e.Property(x => x.ResolvedAt).HasColumnName("resolved_at");
        e.HasIndex(x => new { x.TenantId, x.CorrelationKey }).IsUnique()
            .HasFilter("correlation_key IS NOT NULL");
        // DDL: (tenant_id, case_number) UNIQUE.
        e.HasIndex(x => new { x.TenantId, x.CaseNumber }).IsUnique();
        e.HasIndex(x => x.TenantId);
        e.HasIndex(x => x.SourceId);
        e.HasIndex(x => x.AssignedTo);
    }

    private void ConfigureCaseNote(EntityTypeBuilder<CaseNote> e)
    {
        ConfigureAppendOnly(e, "case_notes");
        e.Property(x => x.CaseId).HasColumnName("case_id");
        e.Property(x => x.Author).HasColumnName("author");
        e.Property(x => x.Note).HasColumnName("note");
        // The one in-service FK for notes: a note belongs to its case.
        // Restrict — a note is history and must never disappear with its case.
        e.HasOne<ExceptionCase>()
            .WithMany()
            .HasForeignKey(x => x.CaseId)
            .OnDelete(DeleteBehavior.Restrict);
        e.HasIndex(x => x.TenantId);
        e.HasIndex(x => x.CaseId);
    }

    private void ConfigureAiRecommendation(EntityTypeBuilder<AiRecommendation> e)
    {
        ConfigureAuditable(e, "ai_recommendations", tb =>
        {
            tb.HasCheckConstraint("CK_AiRecommendations_RecommendationType", "recommendation_type IN ('STOCK', 'PRICE', 'PAYMENT', 'FINANCE')");
            tb.HasCheckConstraint("CK_AiRecommendations_Status", "status IN ('PENDING', 'APPROVED', 'REJECTED', 'EXECUTED')");
        });
        e.Property(x => x.RecommendationType).HasColumnName("recommendation_type");
        e.Property(x => x.EntityId).HasColumnName("entity_id");
        e.Property(x => x.Payload).HasColumnName("payload").HasColumnType("jsonb");
        e.Property(x => x.Confidence).HasColumnName("confidence").HasColumnType("numeric(5,2)");
        e.Property(x => x.Status).HasColumnName("status");
        e.HasIndex(x => x.TenantId);
        e.HasIndex(x => x.EntityId);
    }

    private void ConfigureAiApproval(EntityTypeBuilder<AiApproval> e)
    {
        ConfigureAuditable(e, "ai_approvals", tb =>
            tb.HasCheckConstraint("CK_AiApprovals_Decision", "decision IN ('APPROVED', 'REJECTED')"));
        e.Property(x => x.RecommendationId).HasColumnName("recommendation_id");
        e.Property(x => x.Approver).HasColumnName("approver");
        e.Property(x => x.Decision).HasColumnName("decision");
        e.Property(x => x.Reason).HasColumnName("reason");
        // The one in-service FK for approvals: a decision belongs to its recommendation.
        // Restrict — an approval decision is history and must never disappear with
        // its recommendation.
        e.HasOne<AiRecommendation>()
            .WithMany()
            .HasForeignKey(x => x.RecommendationId)
            .OnDelete(DeleteBehavior.Restrict);
        e.HasIndex(x => x.TenantId);
        e.HasIndex(x => x.RecommendationId);
        e.HasIndex(x => x.Approver);
    }

    private void ConfigureAuditEvent(EntityTypeBuilder<AuditEvent> e)
    {
        ConfigureAppendOnly(e, "audit_events");
        e.Property(x => x.ActorId).HasColumnName("actor_id");
        e.Property(x => x.Action).HasColumnName("action");
        e.Property(x => x.EntityType).HasColumnName("entity_type");
        e.Property(x => x.EntityId).HasColumnName("entity_id");
        e.Property(x => x.BeforePayload).HasColumnName("before_payload").HasColumnType("jsonb");
        e.Property(x => x.AfterPayload).HasColumnName("after_payload").HasColumnType("jsonb");
        e.HasIndex(x => x.TenantId);
        e.HasIndex(x => x.EntityId);
        e.HasIndex(x => x.ActorId);
    }

    private void ConfigureOutbox(EntityTypeBuilder<OutboxEvent> e)
    {
        e.ToTable("outbox_events", "exceptions", tb => tb.HasCheckConstraint("CK_OutboxEvents_Status", "status IN ('PENDING', 'PUBLISHED', 'FAILED')"));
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
        // Mirrors 15_exceptions.sql: the CHECK is in the DDL
        // ('RECEIVED', 'PROCESSED', 'FAILED'), no DEFAULT on status — the
        // Shared Kernel InboxEvent default 'RECEIVED' applies on insert.
        e.ToTable("inbox_events", "exceptions", tb => tb.HasCheckConstraint("CK_InboxEvents_Status", "status IN ('RECEIVED', 'PROCESSED', 'FAILED')"));
        e.HasKey(x => x.EventId);
        e.Property(x => x.EventId).HasColumnName("event_id");
        e.Property(x => x.TenantId).HasColumnName("tenant_id");
        e.Property(x => x.ReceivedAt).HasColumnName("received_at");
        e.Property(x => x.ProcessedAt).HasColumnName("processed_at");
        e.Property(x => x.Status).HasColumnName("status");
        e.HasQueryFilter(x => x.TenantId == _tenantProvider.TenantId);
        e.HasIndex(x => x.Status);
    }

    // Slice 13 deterministic detection + human gate (sql/15 Slice 13 block).
    private void ConfigureSlice13(ModelBuilder modelBuilder)
    {
        var rule = modelBuilder.Entity<DetectionRule>();
        ConfigureAuditable(rule, "detection_rules");
        rule.Property(x => x.Code).HasColumnName("code");
        rule.Property(x => x.Kind).HasColumnName("kind");
        rule.Property(x => x.Threshold).HasColumnName("threshold").HasColumnType("numeric(18,4)");
        rule.Property(x => x.BaseSeverity).HasColumnName("base_severity");
        rule.Property(x => x.SlaHours).HasColumnName("sla_hours");
        rule.Property(x => x.RouteToUserId).HasColumnName("route_to_user_id");
        rule.Property(x => x.IsActive).HasColumnName("is_active");
        rule.HasIndex(x => new { x.TenantId, x.Code }).IsUnique();

        var exec = modelBuilder.Entity<RecommendationExecution>();
        ConfigureAuditable(exec, "recommendation_executions", tb =>
            tb.HasCheckConstraint("CK_RecommendationExecutions_Status",
                "status IN ('PROPOSED', 'APPROVED', 'REJECTED', 'EXECUTED', 'ROLLED_BACK')"));
        exec.Property(x => x.RecommendationId).HasColumnName("recommendation_id");
        exec.Property(x => x.RecommendationType).HasColumnName("recommendation_type");
        exec.Property(x => x.EntityId).HasColumnName("entity_id");
        exec.Property(x => x.SourceKind).HasColumnName("source_kind");
        exec.Property(x => x.BeforeJson).HasColumnName("before_json").HasColumnType("jsonb");
        exec.Property(x => x.AfterJson).HasColumnName("after_json").HasColumnType("jsonb");
        exec.Property(x => x.Explain).HasColumnName("explain");
        exec.Property(x => x.Status).HasColumnName("status");
        exec.Property(x => x.ProposedBy).HasColumnName("proposed_by");
        exec.Property(x => x.ApprovedBy).HasColumnName("approved_by");
        exec.Property(x => x.ExecutedAt).HasColumnName("executed_at");
        exec.Property(x => x.RolledBackAt).HasColumnName("rolled_back_at");
        exec.HasIndex(x => new { x.TenantId, x.Status });

        var audit = modelBuilder.Entity<AuditChainEntry>();
        ConfigureAppendOnly(audit, "audit_chain_entries");
        audit.Property(x => x.Sequence).HasColumnName("sequence");
        audit.Property(x => x.ActorId).HasColumnName("actor_id");
        audit.Property(x => x.Action).HasColumnName("action");
        audit.Property(x => x.EntityType).HasColumnName("entity_type");
        audit.Property(x => x.EntityId).HasColumnName("entity_id");
        audit.Property(x => x.BeforeJson).HasColumnName("before_json").HasColumnType("jsonb");
        audit.Property(x => x.AfterJson).HasColumnName("after_json").HasColumnType("jsonb");
        audit.Property(x => x.PrevHash).HasColumnName("prev_hash");
        audit.Property(x => x.Hash).HasColumnName("hash");
        audit.Property(x => x.SourceService).HasColumnName("source_service");
        audit.Property(x => x.OccurredAt).HasColumnName("occurred_at");
        audit.HasIndex(x => new { x.TenantId, x.Sequence }).IsUnique();
    }
}
