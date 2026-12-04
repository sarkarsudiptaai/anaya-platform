using Anaya.Shared.Kernel;
using Anaya.Warehouse.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Anaya.Warehouse.Tests;

/// <summary>
/// Shared fixture for database tests. One fresh tenant per test run, so rows
/// created by one run never collide with another. Dispose deletes every row
/// created under that tenant (best effort), so repeated runs stay clean.
/// Requires WAREHOUSE_TEST_CONNECTION to be set; see tests/README.md.
///
/// Cleanup order is FK-safe: putaway_lines / pick_lines /
/// stock_transfer_lines before their parents, storage_locations before
/// warehouses — the only foreign keys inside the warehouse schema
/// (sql/07_warehouse.sql). Transfer numbers are globally unique per the
/// DDL, so tests use a fresh number per run (Guid-suffixed).
/// </summary>
public sealed class TestFixture : IDisposable
{
    public string ConnectionString => Environment.GetEnvironmentVariable("WAREHOUSE_TEST_CONNECTION")!;

    public Guid TenantId { get; } = Guid.NewGuid();

    public WarehouseDbContext CreateDbContext()
    {
        var options = new DbContextOptionsBuilder<WarehouseDbContext>()
            .UseNpgsql(ConnectionString)
            .Options;
        var provider = new FixedTenantProvider(TenantId);
        return new WarehouseDbContext(options, provider);
    }

    public WarehouseDbContext CreateDbContext(Guid tenantId)
    {
        var options = new DbContextOptionsBuilder<WarehouseDbContext>()
            .UseNpgsql(ConnectionString)
            .Options;
        var provider = new FixedTenantProvider(tenantId);
        return new WarehouseDbContext(options, provider);
    }

    public void Dispose()
    {
        var connectionString = Environment.GetEnvironmentVariable("WAREHOUSE_TEST_CONNECTION");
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
                "putaway_lines",
                "pick_lines",
                "stock_transfer_lines",
                "putaways",
                "picks",
                "storage_locations",
                "stock_transfers",
                "warehouses",
                "outbox_events",
                "inbox_events",
            };

            foreach (var table in tables)
            {
                try
                {
                    using var command = new NpgsqlCommand(
                        $"DELETE FROM warehouse.{table} WHERE tenant_id = @t", connection);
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
