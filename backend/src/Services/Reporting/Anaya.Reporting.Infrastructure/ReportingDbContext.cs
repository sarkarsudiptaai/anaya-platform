using Anaya.Reporting.Application;
using Anaya.Reporting.Application.Repositories;
using Anaya.Reporting.Domain;
using Anaya.Shared.Kernel;
using Microsoft.Extensions.Configuration;
using MongoDB.Driver;

namespace Anaya.Reporting.Infrastructure;

/// <summary>
/// The Mongo data store for Reporting (database <c>anaya_reporting</c>).
/// There is no EF DbContext and no migrations: the collections are the
/// schema (REPORTING_DESIGN_SPEC.md §2), and the D8 catalog is seeded as
/// documents by the Application layer on first use, never by this class.
///
/// <see cref="SaveChangesAsync"/> is a no-op: Mongo has no change tracker,
/// each repository call is already its own write (spec §5). Handlers still
/// call it once at the end, the same shape as every other service. A
/// standalone mongod has no multi-document transactions, so multi-document
/// consistency is best-effort with the inbox row written first — the
/// consumer's redelivery retries cleanly.
/// </summary>
public sealed class ReportingDbContext : IReportingDbContext, IUnitOfWork
{
    public ReportingDbContext(IMongoClient client, IConfiguration config)
    {
        var connectionString = config.GetConnectionString("Reporting")
            ?? "mongodb://localhost:27017/anaya_reporting";
        var databaseName = MongoUrl.Create(connectionString).DatabaseName ?? "anaya_reporting";
        Database = client.GetDatabase(databaseName);
    }

    public IMongoDatabase Database { get; }

    public IMongoCollection<KpiDefinition> KpiDefinitions =>
        Database.GetCollection<KpiDefinition>("kpi_definitions");

    public IMongoCollection<ReportDefinition> ReportDefinitions =>
        Database.GetCollection<ReportDefinition>("report_definitions");

    public IMongoCollection<KpiValue> KpiValues =>
        Database.GetCollection<KpiValue>("kpi_values");

    public IMongoCollection<ReportSnapshot> ReportSnapshots =>
        Database.GetCollection<ReportSnapshot>("report_snapshots");

    public IMongoCollection<Dashboard> Dashboards =>
        Database.GetCollection<Dashboard>("dashboards");

    public IMongoCollection<Dashlet> Dashlets =>
        Database.GetCollection<Dashlet>("dashlets");

    public IMongoCollection<TenantKpiDefinition> TenantKpiDefinitions =>
        Database.GetCollection<TenantKpiDefinition>("tenant_kpi_definitions");

    public IMongoCollection<ReportSchedule> ReportSchedules =>
        Database.GetCollection<ReportSchedule>("report_schedules");

    public IMongoCollection<OutboxEvent> OutboxEvents =>
        Database.GetCollection<OutboxEvent>("outbox_events");

    public IMongoCollection<InboxEvent> InboxEvents =>
        Database.GetCollection<InboxEvent>("inbox_events");

    /// <summary>
    /// No-op (see the class comment): every repository call already wrote.
    /// Returns 0 — there is no change count to report.
    /// </summary>
    public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(0);

    /// <summary>
    /// Creates the indexes the design spec names (REPORTING_DESIGN_SPEC.md
    /// §1) plus the query indexes the relay and the dashboard read need.
    /// Safe to call repeatedly — index creation is idempotent when the
    /// definition matches. Called from <see cref="ReportingIndexInitializer"/>
    /// at startup, never on the request path, so the API starts even when
    /// Mongo is down (readiness stays 503 until Mongo answers).
    /// </summary>
    public async Task EnsureIndexesAsync(CancellationToken ct = default)
    {
        // Spec §1: definitions unique per (tenant, catalog id).
        await KpiDefinitions.Indexes.CreateOneAsync(
            new CreateIndexModel<KpiDefinition>(
                Builders<KpiDefinition>.IndexKeys
                    .Ascending(e => e.TenantId)
                    .Ascending(e => e.KpiId),
                new CreateIndexOptions { Unique = true }), cancellationToken: ct);
        await ReportDefinitions.Indexes.CreateOneAsync(
            new CreateIndexModel<ReportDefinition>(
                Builders<ReportDefinition>.IndexKeys
                    .Ascending(e => e.TenantId)
                    .Ascending(e => e.ReportId),
                new CreateIndexOptions { Unique = true }), cancellationToken: ct);

        // Spec §1: one value row per (tenant, kpi, period, dimensions).
        await KpiValues.Indexes.CreateOneAsync(
            new CreateIndexModel<KpiValue>(
                Builders<KpiValue>.IndexKeys
                    .Ascending(e => e.TenantId)
                    .Ascending(e => e.KpiId)
                    .Ascending(e => e.Period)
                    .Ascending(e => e.Dimensions),
                new CreateIndexOptions { Unique = true }), cancellationToken: ct);

        // One snapshot per (tenant, report, period, dimensions): the
        // recompute overwrites the row for its key, so a duplicate would
        // break GetByKeyAsync. Not named in the spec, but implied by it.
        await ReportSnapshots.Indexes.CreateOneAsync(
            new CreateIndexModel<ReportSnapshot>(
                Builders<ReportSnapshot>.IndexKeys
                    .Ascending(e => e.TenantId)
                    .Ascending(e => e.ReportId)
                    .Ascending(e => e.Period)
                    .Ascending(e => e.Dimensions),
                new CreateIndexOptions { Unique = true }), cancellationToken: ct);

        // Query index for the dashboard read (dashlets of one dashboard,
        // in position order).
        await Dashlets.Indexes.CreateOneAsync(
            new CreateIndexModel<Dashlet>(
                Builders<Dashlet>.IndexKeys
                    .Ascending(e => e.TenantId)
                    .Ascending(e => e.DashboardId)), cancellationToken: ct);

        // Query index for the relay (PENDING rows, oldest first).
        await OutboxEvents.Indexes.CreateOneAsync(
            new CreateIndexModel<OutboxEvent>(
                Builders<OutboxEvent>.IndexKeys
                    .Ascending(e => e.Status)
                    .Ascending(e => e.OccurredAt)), cancellationToken: ct);

        // Spec §1: the inbox event id is the exactly-once key.
        await InboxEvents.Indexes.CreateOneAsync(
            new CreateIndexModel<InboxEvent>(
                Builders<InboxEvent>.IndexKeys.Ascending(e => e.EventId),
                new CreateIndexOptions { Unique = true }), cancellationToken: ct);
    }
}
