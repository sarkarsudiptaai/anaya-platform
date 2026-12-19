using Anaya.Pos.Infrastructure;
using Anaya.Shared.Kernel;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Anaya.Pos.Tests;

/// <summary>
/// Shared fixture for database tests. One fresh tenant per test run, so rows
/// created by one run never collide with another. Dispose deletes every row
/// created under that tenant (best effort), so repeated runs stay clean.
/// Requires POS_TEST_CONNECTION to be set; see tests/README.md.
///
/// Cleanup order is FK-safe: sale_lines / sale_payments / voids before
/// sales, sales before day_sessions — the only foreign keys inside the pos
/// schema (sql/08_pos.sql). Invoice numbers and idempotency keys are unique
/// per the DDL, so tests use a fresh number/key per run (Guid-suffixed).
/// </summary>
public sealed class TestFixture : IDisposable
{
    public string ConnectionString => Environment.GetEnvironmentVariable("POS_TEST_CONNECTION")!;

    public Guid TenantId { get; } = Guid.NewGuid();

    public PosDbContext CreateDbContext()
    {
        var options = new DbContextOptionsBuilder<PosDbContext>()
            .UseNpgsql(ConnectionString)
            .Options;
        var provider = new FixedTenantProvider(TenantId);
        return new PosDbContext(options, provider);
    }

    public PosDbContext CreateDbContext(Guid tenantId)
    {
        var options = new DbContextOptionsBuilder<PosDbContext>()
            .UseNpgsql(ConnectionString)
            .Options;
        var provider = new FixedTenantProvider(tenantId);
        return new PosDbContext(options, provider);
    }

    public void Dispose()
    {
        var connectionString = Environment.GetEnvironmentVariable("POS_TEST_CONNECTION");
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
                "sale_lines",
                "sale_payments",
                "voids",
                "sales",
                "day_sessions",
                "offline_sync_queue",
                "sync_conflicts",
                "pos_audit_log",
                "outbox_events",
                "inbox_events",
            };

            foreach (var table in tables)
            {
                try
                {
                    using var command = new NpgsqlCommand(
                        $"DELETE FROM pos.{table} WHERE tenant_id = @t", connection);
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
