using Anaya.Exceptions.Infrastructure;
using Anaya.Shared.Kernel;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Anaya.Exceptions.Tests;

/// <summary>
/// Shared fixture for database tests. One fresh tenant per test run, so rows
/// created by one run never collide with another. Dispose deletes every row
/// created under that tenant (best effort), so repeated runs stay clean.
/// Requires EXCEPTIONS_TEST_CONNECTION to be set; see tests/README.md.
///
/// Exceptions has two foreign keys inside its schema (case_notes.case_id →
/// exception_cases.id and ai_approvals.recommendation_id →
/// ai_recommendations.id, both Restrict), so cleanup deletes notes and
/// approvals before cases and recommendations; the remaining tables are
/// listed in dependency order anyway for readability. Case number is
/// unique per tenant, so tests use fresh values per run.
/// </summary>
public sealed class TestFixture : IDisposable
{
    public string ConnectionString => Environment.GetEnvironmentVariable("EXCEPTIONS_TEST_CONNECTION")!;

    public Guid TenantId { get; } = Guid.NewGuid();

    public ExceptionsDbContext CreateDbContext()
    {
        var options = new DbContextOptionsBuilder<ExceptionsDbContext>()
            .UseNpgsql(ConnectionString)
            .Options;
        var provider = new FixedTenantProvider(TenantId);
        return new ExceptionsDbContext(options, provider);
    }

    public ExceptionsDbContext CreateDbContext(Guid tenantId)
    {
        var options = new DbContextOptionsBuilder<ExceptionsDbContext>()
            .UseNpgsql(ConnectionString)
            .Options;
        var provider = new FixedTenantProvider(tenantId);
        return new ExceptionsDbContext(options, provider);
    }

    public void Dispose()
    {
        var connectionString = Environment.GetEnvironmentVariable("EXCEPTIONS_TEST_CONNECTION");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return;
        }

        try
        {
            using var connection = new NpgsqlConnection(connectionString);
            connection.Open();

            // Approvals and notes first: the FKs to recommendations and
            // cases are Restrict.
            string[] tables =
            {
                "ai_approvals",
                "case_notes",
                "ai_recommendations",
                "exception_cases",
                "anomaly_events",
                "audit_events",
                "outbox_events",
                "inbox_events",
            };

            foreach (var table in tables)
            {
                try
                {
                    using var command = new NpgsqlCommand(
                        $"DELETE FROM exceptions.{table} WHERE tenant_id = @t", connection);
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
