using Anaya.Inventory.Infrastructure;
using Anaya.Shared.Kernel;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Anaya.Inventory.Tests;

/// <summary>
/// Shared fixture for database tests. One fresh tenant per test run, so rows
/// created by one run never collide with another. Dispose deletes every row
/// created under that tenant (best effort), so repeated runs stay clean.
/// Requires INVENTORY_TEST_CONNECTION to be set; see tests/README.md.
///
/// Cleanup order is FK-safe: cycle_count_lines before cycle_counts — the
/// only foreign key inside the inventory schema (sql/06_inventory.sql).
/// Every other table is FK-free (the ledger's batch_id has no FK
/// constraint — the DeleteBatch guard is application-level, not the
/// database's).
/// </summary>
public sealed class TestFixture : IDisposable
{
    public string ConnectionString => Environment.GetEnvironmentVariable("INVENTORY_TEST_CONNECTION")!;

    public Guid TenantId { get; } = Guid.NewGuid();

    public InventoryDbContext CreateDbContext()
    {
        var options = new DbContextOptionsBuilder<InventoryDbContext>()
            .UseNpgsql(ConnectionString)
            .Options;
        var provider = new FixedTenantProvider(TenantId);
        return new InventoryDbContext(options, provider);
    }

    public void Dispose()
    {
        var connectionString = Environment.GetEnvironmentVariable("INVENTORY_TEST_CONNECTION");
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
                "cycle_count_lines",
                "inventory_ledger",
                "stock_reservations",
                "stock_allocations",
                "stock_adjustments",
                "cycle_counts",
                "stock_balances",
                "batches",
                "reason_codes",
                "outbox_events",
                "inbox_events",
            };

            foreach (var table in tables)
            {
                try
                {
                    using var command = new NpgsqlCommand(
                        $"DELETE FROM inventory.{table} WHERE tenant_id = @t", connection);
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
