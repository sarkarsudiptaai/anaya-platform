using Anaya.Identity.Infrastructure;
using Anaya.Shared.Kernel;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Anaya.Identity.Tests;

/// <summary>
/// Shared fixture for database tests. One fresh tenant per test run, so rows
/// created by one run never collide with another. Dispose deletes every row
/// created under that tenant (best effort), so repeated runs stay clean.
/// Requires IDENTITY_TEST_CONNECTION to be set; see tests/README.md.
///
/// NOTE: rows created through the API under a *different* tenant id (e.g.
/// the tenant created by POST /api/tenants, which gets its own id) are NOT
/// covered by this fixture — the API tests delete those themselves
/// (IdentityApiTests.DeleteTenantDataAsync). This fixture only covers rows
/// stamped with <see cref="TenantId"/>.
/// </summary>
public sealed class TestFixture : IDisposable
{
    public string ConnectionString => Environment.GetEnvironmentVariable("IDENTITY_TEST_CONNECTION")!;

    public Guid TenantId { get; } = Guid.NewGuid();

    public IdentityDbContext CreateDbContext()
    {
        var options = new DbContextOptionsBuilder<IdentityDbContext>()
            .UseNpgsql(ConnectionString)
            .Options;
        var provider = new FixedTenantProvider(TenantId);
        return new IdentityDbContext(options, provider);
    }

    public void Dispose()
    {
        var connectionString = Environment.GetEnvironmentVariable("IDENTITY_TEST_CONNECTION");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return;
        }

        try
        {
            using var connection = new NpgsqlConnection(connectionString);
            connection.Open();

            // FK-safe order: children first, parents last. Every table here
            // carries tenant_id — except tenants itself, where the row IS the
            // tenant and the key is id.
            string[] tables =
            {
                "refresh_tokens",
                "user_identities",
                "user_stores",
                "user_roles",
                "role_permissions",
                "approval_limits",
                "registers",
                "stores",
                "regions",
                "organisations",
                "users",
                "roles",
                "permissions",
                "tenants",
                "outbox_events",
                "inbox_events",
            };

            foreach (var table in tables)
            {
                try
                {
                    // tenants has no tenant_id column; the tenant row is
                    // identified by its own id.
                    var column = table == "tenants" ? "id" : "tenant_id";
                    using var command = new NpgsqlCommand(
                        $"DELETE FROM identity.{table} WHERE {column} = @t", connection);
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
