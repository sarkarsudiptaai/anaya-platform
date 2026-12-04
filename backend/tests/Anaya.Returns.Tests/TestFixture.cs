using Anaya.Returns.Infrastructure;
using Anaya.Shared.Kernel;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Anaya.Returns.Tests;

/// <summary>
/// Shared fixture for database tests. One fresh tenant per test run, so rows
/// created by one run never collide with another. Dispose deletes every row
/// created under that tenant (best effort), so repeated runs stay clean.
/// Requires RETURNS_TEST_CONNECTION to be set; see tests/README.md.
///
/// Cleanup order is FK-safe: return_lines / inspections / refunds /
/// exchanges before returns — the foreign keys inside the returns schema
/// (sql/10_returns.sql). Return numbers and idempotency keys are unique per
/// the DDL, so tests use a fresh number/key per run (Guid-suffixed).
/// </summary>
public sealed class TestFixture : IDisposable
{
    public string ConnectionString => Environment.GetEnvironmentVariable("RETURNS_TEST_CONNECTION")!;

    public Guid TenantId { get; } = Guid.NewGuid();

    public ReturnsDbContext CreateDbContext()
    {
        var options = new DbContextOptionsBuilder<ReturnsDbContext>()
            .UseNpgsql(ConnectionString)
            .Options;
        var provider = new FixedTenantProvider(TenantId);
        return new ReturnsDbContext(options, provider);
    }

    public ReturnsDbContext CreateDbContext(Guid tenantId)
    {
        var options = new DbContextOptionsBuilder<ReturnsDbContext>()
            .UseNpgsql(ConnectionString)
            .Options;
        var provider = new FixedTenantProvider(tenantId);
        return new ReturnsDbContext(options, provider);
    }

    public void Dispose()
    {
        var connectionString = Environment.GetEnvironmentVariable("RETURNS_TEST_CONNECTION");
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
                "return_lines",
                "inspections",
                "refunds",
                "exchanges",
                "returns",
                "outbox_events",
                "inbox_events",
            };

            foreach (var table in tables)
            {
                try
                {
                    using var command = new NpgsqlCommand(
                        $"DELETE FROM returns.{table} WHERE tenant_id = @t", connection);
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
