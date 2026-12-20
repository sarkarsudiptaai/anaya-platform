using Anaya.Planning.Application;
using Anaya.Planning.Application.Repositories;
using Anaya.Planning.Domain;
using Anaya.Shared.Kernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Anaya.Planning.Infrastructure;

/// <summary>
/// Maps to the existing tables created by sql/14_planning.sql. The schema is managed
/// by those SQL files (Babi runs them); this context NEVER calls EnsureCreated or
/// Migrate, and there are no EF migrations in this service.
///
/// Cross-service references (master-data stores/SKUs/categories, the purchase
/// order a replenishment approval follows on to) are plain uuid columns with no
/// FK. The one in-service FK is forecast_evaluations.forecast_id → forecasts(id),
/// Restrict — an evaluation is the record of a forecast's accuracy and must never
/// disappear with its forecast.
///
/// Every domain entity is IAuditable. NOTE: Planning's Domain defines its own
/// <c>Anaya.Planning.Domain.IAuditable</c> / <c>IHasTenant</c> /
/// <c>IHasCreatedAt</c> (Domain/Interfaces.cs), shadowing the Shared Kernel
/// ones — so the audit helpers here constrain on <c>Domain.IAuditable</c> etc.
/// explicitly, and this file never relies on an unqualified <c>IAuditable</c>.
/// No table has a database-generated column. Money is numeric(18,2),
/// quantities numeric(18,4), WAPE/Bias numeric(8,4). DateOnly maps to the SQL
/// <c>date</c> columns (assortments.effective_from) via Npgsql's default mapping.
/// </summary>
public sealed class PlanningDbContext : DbContext, IPlanningDbContext, IUnitOfWork
{
    private readonly ITenantProvider _tenantProvider;

    public PlanningDbContext(DbContextOptions<PlanningDbContext> options, ITenantProvider tenantProvider)
        : base(options)
    {
        _tenantProvider = tenantProvider;
    }

    public DbSet<Plan> Plans => Set<Plan>();
    public DbSet<Forecast> Forecasts => Set<Forecast>();
    public DbSet<ForecastEvaluation> ForecastEvaluations => Set<ForecastEvaluation>();
    public DbSet<ReplenishmentSuggestion> ReplenishmentSuggestions => Set<ReplenishmentSuggestion>();
    public DbSet<OtbBudget> OtbBudgets => Set<OtbBudget>();
    public DbSet<Assortment> Assortments => Set<Assortment>();
    public DbSet<ReplenishmentParameter> ReplenishmentParameters => Set<ReplenishmentParameter>();
    public DbSet<DemandActual> DemandActuals => Set<DemandActual>();
    public DbSet<ForecastRun> ForecastRuns => Set<ForecastRun>();
    public DbSet<PlanningCalendarPeriod> PlanningCalendarPeriods => Set<PlanningCalendarPeriod>();
    public DbSet<OtbCommitment> OtbCommitments => Set<OtbCommitment>();
    public DbSet<OutboxEvent> OutboxEvents => Set<OutboxEvent>();
    public DbSet<InboxEvent> InboxEvents => Set<InboxEvent>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ConfigurePlan(modelBuilder.Entity<Plan>());
        ConfigureForecast(modelBuilder.Entity<Forecast>());
        ConfigureForecastEvaluation(modelBuilder.Entity<ForecastEvaluation>());
        ConfigureReplenishmentSuggestion(modelBuilder.Entity<ReplenishmentSuggestion>());
        ConfigureOtbBudget(modelBuilder.Entity<OtbBudget>());
        ConfigureAssortment(modelBuilder.Entity<Assortment>());
        ConfigureReplenishmentParameter(modelBuilder.Entity<ReplenishmentParameter>());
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
        entity.ToTable(table, "planning", tb => tableConfig?.Invoke(tb));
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

    private void ConfigurePlan(EntityTypeBuilder<Plan> e)
    {
        ConfigureAuditable(e, "plans", tb =>
        {
            tb.HasCheckConstraint("CK_Plans_PlanType", "plan_type IN ('SALES', 'OTB', 'ASSORTMENT')");
            tb.HasCheckConstraint("CK_Plans_Status", "status IN ('DRAFT', 'APPROVED')");
        });
        e.Property(x => x.PlanType).HasColumnName("plan_type");
        e.Property(x => x.Period).HasColumnName("period");
        e.Property(x => x.StoreId).HasColumnName("store_id");
        e.Property(x => x.Status).HasColumnName("status");
        e.HasIndex(x => x.TenantId);
        e.HasIndex(x => x.StoreId);
    }

    private void ConfigureForecast(EntityTypeBuilder<Forecast> e)
    {
        ConfigureAuditable(e, "forecasts");
        e.Property(x => x.SkuId).HasColumnName("sku_id");
        e.Property(x => x.StoreId).HasColumnName("store_id");
        e.Property(x => x.Period).HasColumnName("period");
        e.Property(x => x.ForecastQty).HasColumnName("forecast_qty").HasColumnType("numeric(18,4)");
        e.Property(x => x.ActualQty).HasColumnName("actual_qty").HasColumnType("numeric(18,4)");
        // DDL: (tenant_id, sku_id, store_id, period) UNIQUE.
        e.HasIndex(x => new { x.TenantId, x.SkuId, x.StoreId, x.Period }).IsUnique();
        e.HasIndex(x => x.TenantId);
        e.HasIndex(x => x.SkuId);
        e.HasIndex(x => x.StoreId);
    }

    private void ConfigureForecastEvaluation(EntityTypeBuilder<ForecastEvaluation> e)
    {
        ConfigureAuditable(e, "forecast_evaluations");
        e.Property(x => x.ForecastId).HasColumnName("forecast_id");
        e.Property(x => x.Wape).HasColumnName("wape").HasColumnType("numeric(8,4)");
        e.Property(x => x.Bias).HasColumnName("bias").HasColumnType("numeric(8,4)");
        e.Property(x => x.EvaluatedAt).HasColumnName("evaluated_at");
        // The one in-service FK: an evaluation belongs to its forecast.
        // Restrict — an evaluation must never disappear with its forecast.
        e.HasOne<Forecast>()
            .WithMany()
            .HasForeignKey(x => x.ForecastId)
            .OnDelete(DeleteBehavior.Restrict);
        e.HasIndex(x => x.TenantId);
        e.HasIndex(x => x.ForecastId);
    }

    private void ConfigureReplenishmentSuggestion(EntityTypeBuilder<ReplenishmentSuggestion> e)
    {
        ConfigureAuditable(e, "replenishment_suggestions", tb =>
            tb.HasCheckConstraint("CK_ReplenishmentSuggestions_Status", "status IN ('PENDING', 'APPROVED', 'REJECTED', 'ORDERED')"));
        e.Property(x => x.SkuId).HasColumnName("sku_id");
        e.Property(x => x.StoreId).HasColumnName("store_id");
        e.Property(x => x.SuggestedQty).HasColumnName("suggested_qty").HasColumnType("numeric(18,4)");
        e.Property(x => x.Reason).HasColumnName("reason");
        e.Property(x => x.Status).HasColumnName("status");
        e.Property(x => x.ApprovedBy).HasColumnName("approved_by");
        e.Property(x => x.SourceKind).HasColumnName("source_kind");
        e.Property(x => x.SupplierId).HasColumnName("supplier_id");
        e.Property(x => x.FromStoreId).HasColumnName("from_store_id");
        e.Property(x => x.ParameterId).HasColumnName("parameter_id");
        e.Property(x => x.LinkedDocumentId).HasColumnName("linked_document_id");
        e.Property(x => x.AtpAtSignal).HasColumnName("atp_at_signal").HasColumnType("numeric(18,4)");
        e.Property(x => x.InTransitAtSignal).HasColumnName("in_transit_at_signal").HasColumnType("numeric(18,4)");
        e.HasIndex(x => x.TenantId);
        e.HasIndex(x => x.SkuId);
        e.HasIndex(x => x.StoreId);
    }

    private void ConfigureReplenishmentParameter(EntityTypeBuilder<ReplenishmentParameter> e)
    {
        ConfigureAuditable(e, "replenishment_parameters", tb =>
            tb.HasCheckConstraint("CK_ReplenishmentParameters_SourceKind", "source_kind IN ('PO', 'TRANSFER')"));
        e.Property(x => x.SkuId).HasColumnName("sku_id");
        e.Property(x => x.StoreId).HasColumnName("store_id");
        e.Property(x => x.ReorderPointQty).HasColumnName("reorder_point_qty").HasColumnType("numeric(18,4)");
        e.Property(x => x.MinQty).HasColumnName("min_qty").HasColumnType("numeric(18,4)");
        e.Property(x => x.MaxQty).HasColumnName("max_qty").HasColumnType("numeric(18,4)");
        e.Property(x => x.SafetyStockQty).HasColumnName("safety_stock_qty").HasColumnType("numeric(18,4)");
        e.Property(x => x.LeadTimeDays).HasColumnName("lead_time_days");
        e.Property(x => x.PresentationQty).HasColumnName("presentation_qty").HasColumnType("numeric(18,4)");
        e.Property(x => x.SourceKind).HasColumnName("source_kind");
        e.Property(x => x.SupplierId).HasColumnName("supplier_id");
        e.Property(x => x.FromStoreId).HasColumnName("from_store_id");
        e.Property(x => x.IsActive).HasColumnName("is_active");
        e.HasIndex(x => new { x.TenantId, x.SkuId, x.StoreId }).IsUnique();
    }
    private void ConfigureOtbBudget(EntityTypeBuilder<OtbBudget> e)
    {
        ConfigureAuditable(e, "otb_budgets");
        e.Property(x => x.Period).HasColumnName("period");
        e.Property(x => x.CategoryId).HasColumnName("category_id");
        e.Property(x => x.BudgetAmount).HasColumnName("budget_amount").HasColumnType("numeric(18,2)");
        e.Property(x => x.SpentAmount).HasColumnName("spent_amount").HasColumnType("numeric(18,2)");
        e.HasIndex(x => x.TenantId);
        e.HasIndex(x => x.CategoryId);
    }

    private void ConfigureAssortment(EntityTypeBuilder<Assortment> e)
    {
        ConfigureAuditable(e, "assortments", tb =>
            tb.HasCheckConstraint("CK_Assortments_Status", "status IN ('LISTED', 'DELISTED')"));
        e.Property(x => x.StoreId).HasColumnName("store_id");
        e.Property(x => x.SkuId).HasColumnName("sku_id");
        e.Property(x => x.Status).HasColumnName("status");
        e.Property(x => x.EffectiveFrom).HasColumnName("effective_from");
        // DDL: (tenant_id, store_id, sku_id) UNIQUE.
        e.HasIndex(x => new { x.TenantId, x.StoreId, x.SkuId }).IsUnique();
        e.HasIndex(x => x.TenantId);
        e.HasIndex(x => x.StoreId);
        e.HasIndex(x => x.SkuId);
    }

    private void ConfigureOutbox(EntityTypeBuilder<OutboxEvent> e)
    {
        e.ToTable("outbox_events", "planning", tb => tb.HasCheckConstraint("CK_OutboxEvents_Status", "status IN ('PENDING', 'PUBLISHED', 'FAILED')"));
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
        // Mirrors 14_planning.sql: the CHECK is in the DDL
        // ('RECEIVED', 'PROCESSED', 'FAILED'), no DEFAULT on status — the
        // Shared Kernel InboxEvent default 'RECEIVED' applies on insert.
        e.ToTable("inbox_events", "planning", tb => tb.HasCheckConstraint("CK_InboxEvents_Status", "status IN ('RECEIVED', 'PROCESSED', 'FAILED')"));
        e.HasKey(x => x.EventId);
        e.Property(x => x.EventId).HasColumnName("event_id");
        e.Property(x => x.TenantId).HasColumnName("tenant_id");
        e.Property(x => x.ReceivedAt).HasColumnName("received_at");
        e.Property(x => x.ProcessedAt).HasColumnName("processed_at");
        e.Property(x => x.Status).HasColumnName("status");
        e.HasQueryFilter(x => x.TenantId == _tenantProvider.TenantId);
        e.HasIndex(x => x.Status);
    }

    // Slice 13 deterministic engines (sql/14 Slice 13 block).
    private void ConfigureSlice13(ModelBuilder modelBuilder)
    {
        var actual = modelBuilder.Entity<DemandActual>();
        ConfigureAuditable(actual, "demand_actuals", tb =>
            tb.HasCheckConstraint("CK_DemandActuals_Source",
                "source IN ('POS', 'ORDERS', 'RETURNS', 'PRODUCTION')"));
        actual.Property(x => x.SkuId).HasColumnName("sku_id");
        actual.Property(x => x.StoreId).HasColumnName("store_id");
        actual.Property(x => x.Period).HasColumnName("period");
        actual.Property(x => x.Source).HasColumnName("source");
        actual.Property(x => x.Qty).HasColumnName("qty").HasColumnType("numeric(18,4)");
        actual.Property(x => x.SourceDocumentKey).HasColumnName("source_document_key");
        actual.HasIndex(x => new { x.TenantId, x.SourceDocumentKey }).IsUnique();
        actual.HasIndex(x => new { x.TenantId, x.SkuId, x.StoreId, x.Period });

        var run = modelBuilder.Entity<ForecastRun>();
        ConfigureAuditable(run, "forecast_runs");
        run.Property(x => x.SkuId).HasColumnName("sku_id");
        run.Property(x => x.StoreId).HasColumnName("store_id");
        run.Property(x => x.Method).HasColumnName("method");
        run.Property(x => x.ParametersJson).HasColumnName("parameters_json").HasColumnType("jsonb");
        run.Property(x => x.HorizonPeriods).HasColumnName("horizon_periods");
        run.Property(x => x.HistoryPeriods).HasColumnName("history_periods");
        run.Property(x => x.Explain).HasColumnName("explain");
        run.Property(x => x.RunBy).HasColumnName("run_by");
        run.HasIndex(x => new { x.TenantId, x.SkuId, x.StoreId });

        var cal = modelBuilder.Entity<PlanningCalendarPeriod>();
        ConfigureAuditable(cal, "planning_calendar_periods", tb =>
            tb.HasCheckConstraint("CK_PlanningCalendar_Granularity",
                "granularity IN ('WEEK', 'MONTH')"));
        cal.Property(x => x.Code).HasColumnName("code");
        cal.Property(x => x.Granularity).HasColumnName("granularity");
        cal.Property(x => x.StartsOn).HasColumnName("starts_on");
        cal.Property(x => x.EndsOn).HasColumnName("ends_on");
        cal.Property(x => x.IsOpen).HasColumnName("is_open");
        cal.HasIndex(x => new { x.TenantId, x.Code }).IsUnique();

        var otb = modelBuilder.Entity<OtbCommitment>();
        ConfigureAuditable(otb, "otb_commitments", tb =>
            tb.HasCheckConstraint("CK_OtbCommitments_Status",
                "status IN ('COMMITTED', 'RELEASED')"));
        otb.Property(x => x.OtbBudgetId).HasColumnName("otb_budget_id");
        otb.Property(x => x.PurchaseOrderId).HasColumnName("purchase_order_id");
        otb.Property(x => x.Amount).HasColumnName("amount").HasColumnType("numeric(18,2)");
        otb.Property(x => x.Status).HasColumnName("status");
        otb.Property(x => x.Decision).HasColumnName("decision");
        otb.HasOne<OtbBudget>().WithMany().HasForeignKey(x => x.OtbBudgetId)
            .OnDelete(DeleteBehavior.Restrict);
        otb.HasIndex(x => new { x.TenantId, x.OtbBudgetId, x.Status });
    }
}
