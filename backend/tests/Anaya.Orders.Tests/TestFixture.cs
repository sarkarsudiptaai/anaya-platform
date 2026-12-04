using Anaya.Orders.Infrastructure;
using Anaya.Shared.Kernel;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Anaya.Orders.Tests;

/// <summary>
/// Shared fixture for database tests. One fresh tenant per test run, so rows
/// created by one run never collide with another. Dispose deletes every row
/// created under that tenant (best effort), so repeated runs stay clean.
/// Requires ORDERS_TEST_CONNECTION to be set; see tests/README.md.
///
/// Cleanup order is FK-safe: fulfilment_lines / deliveries before
/// fulfilments, fulfilments / credit_checks / order_lines before orders,
/// orders before b2b_customers and channels — the foreign keys inside the
/// orders schema (sql/09_orders.sql). Order numbers and idempotency keys
/// are unique per the DDL, so tests use a fresh number/key per run
/// (Guid-suffixed).
/// </summary>
public sealed class TestFixture : IDisposable
{
    public string ConnectionString => Environment.GetEnvironmentVariable("ORDERS_TEST_CONNECTION")!;

    public Guid TenantId { get; } = Guid.NewGuid();

    public OrdersDbContext CreateDbContext()
    {
        var options = new DbContextOptionsBuilder<OrdersDbContext>()
            .UseNpgsql(ConnectionString)
            .Options;
        var provider = new FixedTenantProvider(TenantId);
        return new OrdersDbContext(options, provider);
    }

    public OrdersDbContext CreateDbContext(Guid tenantId)
    {
        var options = new DbContextOptionsBuilder<OrdersDbContext>()
            .UseNpgsql(ConnectionString)
            .Options;
        var provider = new FixedTenantProvider(tenantId);
        return new OrdersDbContext(options, provider);
    }

    public void Dispose()
    {
        var connectionString = Environment.GetEnvironmentVariable("ORDERS_TEST_CONNECTION");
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
                "fulfilment_lines",
                "deliveries",
                "fulfilments",
                "credit_checks",
                "order_lines",
                "orders",
                "b2b_customers",
                "channels",
                "outbox_events",
                "inbox_events",
            };

            foreach (var table in tables)
            {
                try
                {
                    using var command = new NpgsqlCommand(
                        $"DELETE FROM orders.{table} WHERE tenant_id = @t", connection);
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
