using Anaya.Production.Infrastructure;
using Anaya.Shared.Kernel;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Anaya.Production.Tests;

/// <summary>
/// Shared fixture for database tests. One fresh tenant per test run, so rows
/// created by one run never collide with another. Dispose deletes every row
/// created under that tenant (best effort), so repeated runs stay clean.
/// Requires PRODUCTION_TEST_CONNECTION to be set; see tests/README.md.
/// </summary>
public sealed class TestFixture : IDisposable
{
    public string ConnectionString => Environment.GetEnvironmentVariable("PRODUCTION_TEST_CONNECTION")!;

    public Guid TenantId { get; } = Guid.NewGuid();

    public ProductionDbContext CreateDbContext()
    {
        var options = new DbContextOptionsBuilder<ProductionDbContext>()
            .UseNpgsql(ConnectionString)
            .Options;
        var provider = new FixedTenantProvider(TenantId);
        return new ProductionDbContext(options, provider);
    }

    public void Dispose()
    {
        var connectionString = Environment.GetEnvironmentVariable("PRODUCTION_TEST_CONNECTION");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return;
        }

        try
        {
            using var connection = new NpgsqlConnection(connectionString);
            connection.Open();

            // FK-safe order: children first, parents last.
            string[] tables =
            {
                "subcontract_orders",
                "production_costs",
                "scrap_records",
                "by_products",
                "qc_inspections",
                "production_receipts",
                "raw_material_issues",
                "work_orders",
                "bom_lines",
                "boms",
                "work_centres",
                "subcontractors",
                "outbox_events",
                "inbox_events",
            };

            foreach (var table in tables)
            {
                try
                {
                    using var command = new NpgsqlCommand(
                        $"DELETE FROM production.{table} WHERE tenant_id = @t", connection);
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
