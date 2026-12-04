using Anaya.GST.Infrastructure;
using Anaya.Shared.Kernel;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Anaya.GST.Tests;

/// <summary>
/// Shared fixture for database tests. One fresh tenant per test run, so rows
/// created by one run never collide with another. Dispose deletes every row
/// created under that tenant (best effort), so repeated runs stay clean.
/// Requires GST_TEST_CONNECTION to be set; see tests/README.md.
///
/// GST has no foreign keys inside its schema (sql/13_gst.sql carries only
/// unique indexes — cross-service references are plain uuids), so cleanup
/// order does not matter; the tables are listed in dependency order anyway
/// for readability. Filing (return_type, period), e-invoice IRN and e-way
/// bill number are unique per tenant, so tests use a fresh value per run.
/// </summary>
public sealed class TestFixture : IDisposable
{
    public string ConnectionString => Environment.GetEnvironmentVariable("GST_TEST_CONNECTION")!;

    public Guid TenantId { get; } = Guid.NewGuid();

    public GstDbContext CreateDbContext()
    {
        var options = new DbContextOptionsBuilder<GstDbContext>()
            .UseNpgsql(ConnectionString)
            .Options;
        var provider = new FixedTenantProvider(TenantId);
        return new GstDbContext(options, provider);
    }

    public GstDbContext CreateDbContext(Guid tenantId)
    {
        var options = new DbContextOptionsBuilder<GstDbContext>()
            .UseNpgsql(ConnectionString)
            .Options;
        var provider = new FixedTenantProvider(tenantId);
        return new GstDbContext(options, provider);
    }

    public void Dispose()
    {
        var connectionString = Environment.GetEnvironmentVariable("GST_TEST_CONNECTION");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return;
        }

        try
        {
            using var connection = new NpgsqlConnection(connectionString);
            connection.Open();

            string[] tables =
            {
                "gst_filings",
                "e_invoices",
                "e_way_bills",
                "gst_ledger_entries",
                "itc_claims",
                "reconciliations",
                "outbox_events",
                "inbox_events",
            };

            foreach (var table in tables)
            {
                try
                {
                    using var command = new NpgsqlCommand(
                        $"DELETE FROM gst.{table} WHERE tenant_id = @t", connection);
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
