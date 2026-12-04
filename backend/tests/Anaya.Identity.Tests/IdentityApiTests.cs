// Dependency: WebApplicationFactory<Program> needs the Identity API's Program
// class to be public and partial — the API project ends with:
//     public partial class Program { }
// If that line is missing, this file will not compile.

using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Anaya.Identity.Application.Services;
using Anaya.Shared.Kernel;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Npgsql;
using Xunit;

namespace Anaya.Identity.Tests;

/// <summary>
/// End-to-end HTTP tests for the Identity API, running the real application
/// in memory against a real PostgreSQL database. The flow tests need
/// PostgreSQL — see <see cref="RequiresPostgresAttribute"/> and
/// tests/README.md. The two health tests need no database at all.
///
/// The API is pointed at the test database and the fixture tenant by
/// overriding the app's configuration in memory:
///   ConnectionStrings:Identity = IDENTITY_TEST_CONNECTION
///   Tenancy:DefaultTenantId    = fixture TenantId
///   Jwt:SigningKey/Issuer/Audience/AccessTokenMinutes/RefreshTokenDays
///     = fixed test values (a signing key of 32+ chars, so startup's
///     fail-fast key check passes without depending on appsettings files).
///
/// The real OAuth provider is replaced by <see cref="StubExternalAuthProvider"/>
/// (ConfigureTestServices swaps the registered IExternalAuthProvider for the
/// stub): no real provider is called, and the stub proves whatever identity
/// the test sets on it. Login is therefore tested end-to-end — provider
/// identity in, platform tokens out — without any external service.
///
/// ASSUMED endpoint/response surface (blueprint section 9 names the
/// controllers and the status-code mapping, but not the exact routes,
/// request bodies or JSON property names — confirm against
/// Anaya.Identity.Api and align if the parallel build chose otherwise):
///   POST /api/tenants { code, name, adminEmail, adminFullName, ... }
///       → 201, body { id, code, name, ... }
///       No password anywhere: the admin user is email-only and links
///       their OAuth subject on first login, by email match.
///   POST /api/auth/login { authorizationCode, redirectUri }
///       or { idToken } → 200, body
///       { accessToken, refreshToken, expiresInSeconds, userId, tenantId,
///         roles, permissions }
///   POST /api/roles (Bearer, identity.roles.manage)
///       { code, name } → 201, body { id, code, name, ... }
///   POST /api/users/{id}/roles/{roleId} (Bearer, no body) → 204
///   POST /api/auth/refresh { refreshToken } → 200, new pair
///   POST /api/auth/logout (Bearer) { refreshToken } → 204
///   GET  /health → 200, always; GET /health/ready → 200 only when the
///       identity database answers, 503 otherwise.
/// Routes and status codes VERIFIED against Anaya.Identity.Api (read
/// 2026-11-21): ApiControllerBase maps a successful non-generic Result to
/// 204 NoContent, so assign-role and logout are 204, not 200.
/// </summary>
public sealed class IdentityApiTests : IClassFixture<TestFixture>, IDisposable
{
    private readonly TestFixture _fixture;
    private readonly IdentityApiFactory _factory;

    public IdentityApiTests(TestFixture fixture)
    {
        _fixture = fixture;
        _factory = new IdentityApiFactory(fixture);
    }

    public void Dispose() => _factory.Dispose();

    [Fact]
    public async Task GetHealth_Returns200()
    {
        using var client = _factory.CreateClient();

        var response = await client.GetAsync("/health");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task GetHealthReady_WithoutDatabase_Returns503()
    {
        using var factory = new UnreachableDbFactory();
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/health/ready");

        response.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
    }

    [RequiresPostgres]
    public async Task FullFlow_Tenant_Login_CreateRole_AssignRole_Refresh_Logout()
    {
        using var client = _factory.CreateClient();
        var (tenantId, adminEmail) = await CreateTenantAsync(client);

        try
        {
            var login = await LoginAsync(client, adminEmail);
            var accessToken = login.GetProperty("accessToken").GetString();
            var refreshToken = login.GetProperty("refreshToken").GetString();
            accessToken.Should().NotBeNullOrWhiteSpace();
            refreshToken.Should().NotBeNullOrWhiteSpace();
            login.GetProperty("tenantId").GetGuid().Should().Be(tenantId);
            login.GetProperty("roles").EnumerateArray().Select(r => r.GetString())
                .Should().Contain("OWNER");
            var userId = login.GetProperty("userId").GetGuid();

            client.DefaultRequestHeaders.Authorization =
                new AuthenticationHeaderValue("Bearer", accessToken);

            var roleCode = $"ROLE-{Guid.NewGuid():N}";
            var createRoleResponse = await client.PostAsJsonAsync("/api/roles", new
            {
                code = roleCode,
                name = "Test Role",
            });
            createRoleResponse.StatusCode.Should().Be(HttpStatusCode.Created);
            var createdRole = await createRoleResponse.Content.ReadFromJsonAsync<JsonElement>();
            var roleId = createdRole.GetProperty("id").GetGuid();
            createdRole.GetProperty("code").GetString().Should().Be(roleCode);

            var assignResponse = await client.PostAsync(
                $"/api/users/{userId}/roles/{roleId}", content: null);
            assignResponse.StatusCode.Should().Be(HttpStatusCode.NoContent);

            var refreshResponse = await client.PostAsJsonAsync("/api/auth/refresh", new
            {
                refreshToken,
            });
            refreshResponse.StatusCode.Should().Be(HttpStatusCode.OK);
            var refreshed = await refreshResponse.Content.ReadFromJsonAsync<JsonElement>();
            var newAccessToken = refreshed.GetProperty("accessToken").GetString();
            var newRefreshToken = refreshed.GetProperty("refreshToken").GetString();
            newAccessToken.Should().NotBeNullOrWhiteSpace();
            newRefreshToken.Should().NotBeNullOrWhiteSpace();
            newRefreshToken.Should().NotBe(refreshToken);

            client.DefaultRequestHeaders.Authorization =
                new AuthenticationHeaderValue("Bearer", newAccessToken);
            var logoutResponse = await client.PostAsJsonAsync("/api/auth/logout", new
            {
                refreshToken = newRefreshToken,
            });
            logoutResponse.StatusCode.Should().Be(HttpStatusCode.NoContent);

            // The logged-out refresh token is revoked: refresh must fail now.
            var refreshAfterLogout = await client.PostAsJsonAsync("/api/auth/refresh", new
            {
                refreshToken = newRefreshToken,
            });
            refreshAfterLogout.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        }
        finally
        {
            // The tenant created through the API has its own id, not the
            // fixture tenant id — the fixture cannot clean it up.
            await DeleteTenantDataAsync(tenantId);
        }
    }

    [RequiresPostgres]
    public async Task Login_WithUnknownIdentity_Returns401()
    {
        using var client = _factory.CreateClient();
        var (tenantId, _) = await CreateTenantAsync(client);

        try
        {
            // The provider rejects the code: the API must answer 401 and
            // reveal nothing about whether the email exists.
            _factory.AuthStub.Fail = true;
            var response = await client.PostAsJsonAsync("/api/auth/login", new
            {
                authorizationCode = "bad-code",
                redirectUri = "https://localhost/callback",
            });

            response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        }
        finally
        {
            await DeleteTenantDataAsync(tenantId);
        }
    }

    [RequiresPostgres]
    public async Task CreateTenant_WithDuplicateCode_Returns409()
    {
        using var client = _factory.CreateClient();
        var code = $"T-{Guid.NewGuid():N}";
        var adminEmail = $"admin-{Guid.NewGuid():N}@anaya.local";
        Guid tenantId = Guid.Empty;

        try
        {
            var first = await client.PostAsJsonAsync("/api/tenants", new
            {
                code,
                name = "First Tenant",
                adminEmail,
                adminFullName = "Admin User",
            });
            first.StatusCode.Should().Be(HttpStatusCode.Created);
            var created = await first.Content.ReadFromJsonAsync<JsonElement>();
            tenantId = created.GetProperty("id").GetGuid();

            var second = await client.PostAsJsonAsync("/api/tenants", new
            {
                code,
                name = "Second Tenant",
                adminEmail = $"other-{Guid.NewGuid():N}@anaya.local",
                adminFullName = "Other User",
            });

            second.StatusCode.Should().Be(HttpStatusCode.Conflict);
        }
        finally
        {
            if (tenantId != Guid.Empty)
            {
                await DeleteTenantDataAsync(tenantId);
            }
        }
    }

    private static async Task<(Guid TenantId, string AdminEmail)> CreateTenantAsync(
        HttpClient client)
    {
        var adminEmail = $"admin-{Guid.NewGuid():N}@anaya.local";

        var response = await client.PostAsJsonAsync("/api/tenants", new
        {
            code = $"T-{Guid.NewGuid():N}",
            name = "Test Tenant",
            adminEmail,
            adminFullName = "Admin User",
        });

        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return (body.GetProperty("id").GetGuid(), adminEmail);
    }

    private async Task<JsonElement> LoginAsync(
        HttpClient client, string adminEmail)
    {
        // The stub proves an identity whose email matches the tenant admin:
        // the handler links it to the admin user by email match (JIT linking).
        _factory.AuthStub.Fail = false;
        _factory.AuthStub.Identity = new ExternalIdentity(
            "google", $"google-sub-{adminEmail}", adminEmail, "Admin User");

        var response = await client.PostAsJsonAsync("/api/auth/login", new
        {
            authorizationCode = "test-code",
            redirectUri = "https://localhost/callback",
        });

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    /// <summary>
    /// Deletes every row belonging to one tenant, FK-safe order. The
    /// fixture's Dispose only covers rows stamped with the fixture tenant
    /// id; tenants created through the API need this instead.
    /// </summary>
    private async Task DeleteTenantDataAsync(Guid tenantId)
    {
        var connectionString = Environment.GetEnvironmentVariable("IDENTITY_TEST_CONNECTION");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return;
        }

        try
        {
            using var connection = new NpgsqlConnection(connectionString);
            await connection.OpenAsync();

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
                    var column = table == "tenants" ? "id" : "tenant_id";
                    using var command = new NpgsqlCommand(
                        $"DELETE FROM identity.{table} WHERE {column} = @t", connection);
                    command.Parameters.AddWithValue("t", tenantId);
                    await command.ExecuteNonQueryAsync();
                }
                catch
                {
                    // Best effort cleanup.
                }
            }
        }
        catch
        {
            // Best effort cleanup: never fail the test run from here.
        }
    }

    /// <summary>
    /// The test web host, with the connection string and tenant overridden
    /// in memory so the real Program starts against the test database.
    /// The connection-string override is only added when
    /// IDENTITY_TEST_CONNECTION is set, so the no-database health test can
    /// run without it. The real OAuth provider is replaced by
    /// <see cref="StubExternalAuthProvider"/> so no external service is
    /// called: the stub proves whatever identity the test sets on it.
    /// </summary>
    private sealed class IdentityApiFactory : WebApplicationFactory<Program>
    {
        private readonly TestFixture _fixture;

        public IdentityApiFactory(TestFixture fixture)
        {
            _fixture = fixture;
        }

        public StubExternalAuthProvider AuthStub { get; } = new();

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.ConfigureTestServices(services =>
            {
                var descriptor = services.SingleOrDefault(
                    d => d.ServiceType == typeof(IExternalAuthProvider));
                if (descriptor is not null)
                {
                    services.Remove(descriptor);
                }

                services.AddSingleton<IExternalAuthProvider>(AuthStub);
            });

            builder.ConfigureAppConfiguration((_, config) =>
            {
                var overrides = new Dictionary<string, string?>
                {
                    ["Tenancy:DefaultTenantId"] = _fixture.TenantId.ToString(),
                    ["Jwt:SigningKey"] = "test-signing-key-that-is-long-enough-0123456789",
                    ["Jwt:Issuer"] = "anaya-test",
                    ["Jwt:Audience"] = "anaya-test",
                    ["Jwt:AccessTokenMinutes"] = "15",
                    ["Jwt:RefreshTokenDays"] = "7",
                };

                var connectionString =
                    Environment.GetEnvironmentVariable("IDENTITY_TEST_CONNECTION");
                if (!string.IsNullOrWhiteSpace(connectionString))
                {
                    overrides["ConnectionStrings:Identity"] = connectionString;
                }

                config.AddInMemoryCollection(overrides);
            });
        }
    }

    /// <summary>
    /// The same app pointed at a database that can never answer
    /// (loopback port 1 refuses immediately), so /health/ready must
    /// report 503. No real PostgreSQL needed.
    /// </summary>
    private sealed class UnreachableDbFactory : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.ConfigureAppConfiguration((_, config) =>
            {
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ConnectionStrings:Identity"] =
                        "Host=127.0.0.1;Port=1;Database=anaya_identity;Username=postgres;Password=postgres;Timeout=2;CommandTimeout=2",
                    ["Tenancy:DefaultTenantId"] = Guid.NewGuid().ToString(),
                    ["Jwt:SigningKey"] = "test-signing-key-that-is-long-enough-0123456789",
                    ["Jwt:Issuer"] = "anaya-test",
                    ["Jwt:Audience"] = "anaya-test",
                    ["Jwt:AccessTokenMinutes"] = "15",
                    ["Jwt:RefreshTokenDays"] = "7",
                });
            });
        }
    }
}

/// <summary>
/// Stand-in for the external OAuth provider in API tests. The test sets
/// <see cref="Identity"/> to the identity the provider should prove; setting
/// <see cref="Fail"/> makes both methods return the same generic Unauthorized
/// the real provider returns for a bad code or an invalid token. No password
/// of any kind is involved — the provider is the only thing that ever sees
/// credentials.
/// </summary>
internal sealed class StubExternalAuthProvider : IExternalAuthProvider
{
    public ExternalIdentity Identity { get; set; } = new(
        "google", "google-sub-stub", "stub@anaya.local", "Stub User");

    public bool Fail { get; set; }

    public Task<Result<ExternalIdentity>> ExchangeCodeAsync(
        string code, string redirectUri, CancellationToken ct = default)
    {
        return Task.FromResult(Fail
            ? Result<ExternalIdentity>.Failure(Errors.Unauthorized("Invalid identity."))
            : Result<ExternalIdentity>.Success(Identity));
    }

    public Task<Result<ExternalIdentity>> ValidateIdTokenAsync(
        string idToken, CancellationToken ct = default)
    {
        return Task.FromResult(Fail
            ? Result<ExternalIdentity>.Failure(Errors.Unauthorized("Invalid identity."))
            : Result<ExternalIdentity>.Success(Identity));
    }
}
