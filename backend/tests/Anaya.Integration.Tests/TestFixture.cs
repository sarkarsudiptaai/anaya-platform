using Anaya.Integration.Infrastructure;
using Anaya.Shared.Kernel;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Anaya.Integration.Tests;

/// <summary>
/// Shared fixture for database tests. One fresh tenant per test run, so rows
/// created by one run never collide with another. Dispose deletes every row
/// created under that tenant (best effort), so repeated runs stay clean.
/// Requires INTEGRATION_TEST_CONNECTION to be set; see tests/README.md.
///
/// Integration has three foreign keys inside its schema
/// (integration_configs.external_system_id → external_systems.id,
/// webhooks.external_system_id → external_systems.id,
/// webhook_deliveries.webhook_id → webhooks.id), so cleanup deletes
/// deliveries and configs before webhooks and systems; the remaining
/// tables are listed in dependency order anyway for readability. External
/// system code is unique per tenant and config key is unique per
/// (tenant, external system), so tests use fresh values per run.
/// </summary>
public sealed class TestFixture : IDisposable
{
    public string ConnectionString => Environment.GetEnvironmentVariable("INTEGRATION_TEST_CONNECTION")!;

    public Guid TenantId { get; } = Guid.NewGuid();

    public IntegrationDbContext CreateDbContext()
    {
        var options = new DbContextOptionsBuilder<IntegrationDbContext>()
            .UseNpgsql(ConnectionString)
            .Options;
        var provider = new FixedTenantProvider(TenantId);
        return new IntegrationDbContext(options, provider);
    }

    public IntegrationDbContext CreateDbContext(Guid tenantId)
    {
        var options = new DbContextOptionsBuilder<IntegrationDbContext>()
            .UseNpgsql(ConnectionString)
            .Options;
        var provider = new FixedTenantProvider(tenantId);
        return new IntegrationDbContext(options, provider);
    }

    public void Dispose()
    {
        var connectionString = Environment.GetEnvironmentVariable("INTEGRATION_TEST_CONNECTION");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return;
        }

        try
        {
            using var connection = new NpgsqlConnection(connectionString);
            connection.Open();

            // Deliveries and configs first: the FKs to webhooks and
            // external systems are Restrict (no cascade in the DDL).
            string[] tables =
            {
                "webhook_deliveries",
                "integration_configs",
                "webhooks",
                "external_systems",
                "import_jobs",
                "export_jobs",
                "outbox_events",
                "inbox_events",
            };

            foreach (var table in tables)
            {
                try
                {
                    using var command = new NpgsqlCommand(
                        $"DELETE FROM integration.{table} WHERE tenant_id = @t", connection);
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
