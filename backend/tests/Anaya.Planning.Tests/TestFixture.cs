using Anaya.Planning.Infrastructure;
using Anaya.Shared.Kernel;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Anaya.Planning.Tests;

/// <summary>
/// Shared fixture for database tests. One fresh tenant per test run, so rows
/// created by one run never collide with another. Dispose deletes every row
/// created under that tenant (best effort), so repeated runs stay clean.
/// Requires PLANNING_TEST_CONNECTION to be set; see tests/README.md.
///
/// Planning has one foreign key inside its schema (forecast_evaluations.
/// forecast_id → forecasts.id, Restrict), so cleanup deletes evaluations
/// before forecasts; the remaining tables are listed in dependency order
/// anyway for readability. Forecast (SKU, store, period) and assortment
/// (store, SKU) are unique per tenant, so tests use fresh values per run.
/// </summary>
public sealed class TestFixture : IDisposable
{
    public string ConnectionString => Environment.GetEnvironmentVariable("PLANNING_TEST_CONNECTION")!;

    public Guid TenantId { get; } = Guid.NewGuid();

    public PlanningDbContext CreateDbContext()
    {
        var options = new DbContextOptionsBuilder<PlanningDbContext>()
            .UseNpgsql(ConnectionString)
            .Options;
        var provider = new FixedTenantProvider(TenantId);
        return new PlanningDbContext(options, provider);
    }

    public PlanningDbContext CreateDbContext(Guid tenantId)
    {
        var options = new DbContextOptionsBuilder<PlanningDbContext>()
            .UseNpgsql(ConnectionString)
            .Options;
        var provider = new FixedTenantProvider(tenantId);
        return new PlanningDbContext(options, provider);
    }

    public void Dispose()
    {
        var connectionString = Environment.GetEnvironmentVariable("PLANNING_TEST_CONNECTION");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return;
        }

        try
        {
            using var connection = new NpgsqlConnection(connectionString);
            connection.Open();

            // Evaluations first: the FK to forecasts is Restrict.
            string[] tables =
            {
                "forecast_evaluations",
                "forecasts",
                "plans",
                "replenishment_suggestions",
                "otb_budgets",
                "assortments",
                "outbox_events",
                "inbox_events",
            };

            foreach (var table in tables)
            {
                try
                {
                    using var command = new NpgsqlCommand(
                        $"DELETE FROM planning.{table} WHERE tenant_id = @t", connection);
                    command.Parameters.AddWithValue("t", TenantId);
                    command.ExecuteNonQuery();
                }
                catch
                {
                    // Best effort: one table failing must not block the rest.
                }
            }
        }
        catch
        {
            // Best effort cleanup: never fail the test run from Dispose.
        }
    }
}
