using Anaya.Finance.Infrastructure;
using Anaya.Shared.Kernel;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Anaya.Finance.Tests;

/// <summary>
/// Shared fixture for database tests. One fresh tenant per test run, so rows
/// created by one run never collide with another. Dispose deletes every row
/// created under that tenant (best effort), so repeated runs stay clean.
/// Requires FINANCE_TEST_CONNECTION to be set; see tests/README.md.
///
/// Cleanup order is FK-safe: payments / journal_lines before their
/// parents (payables, receivables, journal_entries, gl_accounts);
/// gl_accounts last among the entities (journal_lines reference them, and
/// the self-referencing parent_id). The foreign keys inside the finance
/// schema (sql/12_finance.sql). GL codes and journal entry numbers are
/// unique per tenant, so tests use a fresh code/number per run
/// (Guid-suffixed).
/// </summary>
public sealed class TestFixture : IDisposable
{
    public string ConnectionString => Environment.GetEnvironmentVariable("FINANCE_TEST_CONNECTION")!;

    public Guid TenantId { get; } = Guid.NewGuid();

    public FinanceDbContext CreateDbContext()
    {
        var options = new DbContextOptionsBuilder<FinanceDbContext>()
            .UseNpgsql(ConnectionString)
            .Options;
        var provider = new FixedTenantProvider(TenantId);
        return new FinanceDbContext(options, provider);
    }

    public FinanceDbContext CreateDbContext(Guid tenantId)
    {
        var options = new DbContextOptionsBuilder<FinanceDbContext>()
            .UseNpgsql(ConnectionString)
            .Options;
        var provider = new FixedTenantProvider(tenantId);
        return new FinanceDbContext(options, provider);
    }

    public void Dispose()
    {
        var connectionString = Environment.GetEnvironmentVariable("FINANCE_TEST_CONNECTION");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return;
        }

        try
        {
            using var connection = new NpgsqlConnection(connectionString);
            connection.Open();

            // FK-safe order: children first, parents last. GL accounts go
            // in two passes (children, then parents) because the
            // self-referencing parent_id is Restrict.
            string[] tables =
            {
                "payments",
                "journal_lines",
                "journal_entries",
                "payables",
                "receivables",
                "settlements",
                "bank_accounts",
                "budgets",
                "gl_accounts",
                "outbox_events",
                "inbox_events",
            };

            foreach (var table in tables)
            {
                try
                {
                    if (table == "gl_accounts")
                    {
                        using var children = new NpgsqlCommand(
                            "DELETE FROM finance.gl_accounts " +
                            "WHERE tenant_id = @t AND parent_id IS NOT NULL", connection);
                        children.Parameters.AddWithValue("t", TenantId);
                        children.ExecuteNonQuery();
                    }

                    using var command = new NpgsqlCommand(
                        $"DELETE FROM finance.{table} WHERE tenant_id = @t", connection);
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
