// Dependency: WebApplicationFactory<Program> needs the Customer API's
// Program class to be public and partial — the API project ends with:
//     public partial class Program { }
// If that line is missing, this file will not compile.

using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Anaya.Customer.Infrastructure;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.IdentityModel.Tokens;
using Npgsql;
using Xunit;

namespace Anaya.Customer.Tests;

/// <summary>
/// End-to-end HTTP tests for the Customer API, running the real application
/// in memory against a real PostgreSQL database. Auth is ENFORCED
/// (blueprint §8: JWT bearer <redacted> a fallback policy requiring an
/// authenticated user on every controller; [AllowAnonymous] only on
/// /health and /health/ready). Tests mint their own platform JWTs with
/// the test signing key — the same key/issuer/audience the Api
/// validates — so no Identity service or Keycloak is needed: Customer only
/// validates Identity's tokens, it never logs anyone in.
///
/// The API is pointed at the test database and the fixture tenant by
/// overriding the app's configuration in memory:
///   ConnectionStrings:Customer = CUSTOMER_TEST_CONNECTION (only when set)
///   Tenancy:DefaultTenantId     = fixture TenantId
///   Jwt:SigningKey/Issuer/Audience/AccessTokenMinutes/RefreshTokenDays
///     = fixed test values (a signing key of 32+ chars, so startup's
///     fail-fast key check passes without depending on appsettings files).
/// Tokens carry a tenant_id claim equal to the fixture tenant id, so the
/// HttpContextTenantProvider stamps every row with it and the fixture
/// cleanup (plus DeleteCustomerDataAsync below) can remove them. The
/// token's sub claim is a fixed Guid.
///
/// The full-flow test drives the whole customer + loyalty lifecycle over
/// HTTP: create → enroll → earn (tier up) → redeem (tier down) → expire →
/// adjust → deactivate, checking the outbox rows at the end. Separate
/// tests drive the address default flow, the tier CRUD flow, and the
/// duplicate-code 409.
///
/// VERIFIED endpoint surface (read from Anaya.Customer.Api on 2026-12-04 —
/// controllers declare their own explicit routes):
///   GET  /api/customers → 200, body { items, page, pageSize, total }
///        (customer.read)
///   GET  /api/customers/{id} → 200 (customer.read)
///   GET  /api/customers/{id}/addresses → 200 (customer.read)
///   POST /api/customers → 201, body is the response DTO (customer.write)
///   PUT  /api/customers/{id} → 200 (customer.write)
///   POST /api/customers/{id}/activate, /deactivate → 200 (customer.write)
///   DELETE /api/customers/{id} → 204 (customer.write)
///   GET  /api/customer-addresses/{id} → 200 (customer.read)
///   POST /api/customer-addresses → 201 (customer.write)
///   PUT  /api/customer-addresses/{id} → 200 (customer.write)
///   DELETE /api/customer-addresses/{id} → 204 (customer.write)
///   POST /api/customer-addresses/{id}/set-default → 200 (customer.write)
///   GET  /api/loyalty-accounts/{id} → 200 (customer.read)
///   GET  /api/loyalty-accounts/by-customer/{customerId} → 200
///        (customer.read)
///   GET  /api/loyalty-accounts/{id}/transactions → 200 (customer.read)
///   POST /api/loyalty-accounts/{customerId}/enroll → 201 (customer.write)
///   POST /api/loyalty-accounts/{id}/earn, /redeem, /adjust, /expire
///        → 200 (customer.write)
///   GET  /api/loyalty-tiers → 200 (customer.read)
///   GET  /api/loyalty-tiers/{id} → 200 (customer.read)
///   POST /api/loyalty-tiers → 201 (customer.write)
///   PUT  /api/loyalty-tiers/{id} → 200 (customer.write)
///   DELETE /api/loyalty-tiers/{id} → 204 (customer.write)
///   Status mapping: validation → 400, not_found → 404, conflict → 409,
///   missing/invalid token → 401, authenticated but lacking the
///   permission → 403.
///   Request bodies are the *Request records, camelCase JSON, exactly as
///   the exit-check Swagger flow sends them. Customer codes are unique per
///   tenant, so every test uses a Guid suffix.
/// Tests that touch data need PostgreSQL — see
/// <see cref="RequiresPostgresAttribute"/> and tests/README.md. The health
/// and anonymous/forbidden tests need no database: auth runs before any
/// handler touches it.
/// </summary>
public sealed class CustomerApiTests : IClassFixture<TestFixture>, IDisposable
{
    private const string TestSigningKey = "test-signing-key-that-is-long-enough-0123456789";
    private const string TestIssuer = "anaya-test";
    private const string TestAudience = "anaya-test";

    // Fixed acting user: the token sub claim is the acting user's id.
    private static readonly Guid TestUserId = Guid.Parse("11111111-1111-1111-1111-111111111111");

    private readonly TestFixture _fixture;
    private readonly CustomerApiFactory _factory;

    public CustomerApiTests(TestFixture fixture)
    {
        _fixture = fixture;
        _factory = new CustomerApiFactory(fixture);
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

    [Fact]
    public async Task Anonymous_ListCustomers_Returns401()
    {
        using var client = _factory.CreateClient();

        var response = await client.GetAsync("/api/customers");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Anonymous_GetLoyaltyAccount_Returns401()
    {
        using var client = _factory.CreateClient();

        var response = await client.GetAsync($"/api/loyalty-accounts/{Guid.NewGuid()}");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task ReadOnlyToken_CreateCustomer_Returns403()
    {
        using var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", CreateAccessToken("customer.read"));

        var response = await client.PostAsJsonAsync("/api/customers", new
        {
            code = "CUST-1",
            fullName = "Meera Joshi",
            phone = "9876543210",
            email = "meera@example.com",
            identityKeyType = (string?)null,
        });

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task CreateCustomer_InvalidBody_Returns400()
    {
        using var client = AuthenticatedClient();

        // An empty code fails validation before any handler touches the
        // database.
        var response = await client.PostAsJsonAsync("/api/customers", new
        {
            code = "",
            fullName = "Meera Joshi",
            phone = (string?)null,
            email = (string?)null,
            identityKeyType = (string?)null,
        });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [RequiresPostgres]
    public async Task GetCustomer_UnknownId_Returns404()
    {
        using var client = AuthenticatedClient();

        try
        {
            var response = await client.GetAsync($"/api/customers/{Guid.NewGuid()}");

            response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        }
        finally
        {
            await DeleteCustomerDataAsync(_fixture.TenantId);
        }
    }

    [RequiresPostgres]
    public async Task GetLoyaltyTier_UnknownId_Returns404()
    {
        using var client = AuthenticatedClient();

        try
        {
            var response = await client.GetAsync($"/api/loyalty-tiers/{Guid.NewGuid()}");

            response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        }
        finally
        {
            await DeleteCustomerDataAsync(_fixture.TenantId);
        }
    }

    [RequiresPostgres]
    public async Task ListEndpoints_Return200_WithPagedShape()
    {
        using var client = AuthenticatedClient();
        var suffix = Guid.NewGuid().ToString("N")[..8];

        try
        {
            var customerId = await CreateCustomerAsync(client, suffix);

            var accountId = await EnrollAsync(client, customerId);

            foreach (var path in new[]
            {
                "/api/customers",
                $"/api/customers/{customerId}/addresses",
                $"/api/loyalty-accounts/{accountId}/transactions",
                "/api/loyalty-tiers",
            })
            {
                var response = await client.GetAsync(path);
                response.StatusCode.Should().Be(HttpStatusCode.OK);
                var listBody = await response.Content.ReadFromJsonAsync<JsonElement>();
                listBody.GetProperty("items").ValueKind.Should().Be(JsonValueKind.Array);
                listBody.GetProperty("total").GetInt32().Should().BeGreaterThanOrEqualTo(0);
            }

            foreach (var path in new[]
            {
                $"/api/customers/{customerId}",
                $"/api/loyalty-accounts/{accountId}",
                $"/api/loyalty-accounts/by-customer/{customerId}",
            })
            {
                var response = await client.GetAsync(path);
                response.StatusCode.Should().Be(HttpStatusCode.OK);
            }
        }
        finally
        {
            await DeleteCustomerDataAsync(_fixture.TenantId);
        }
    }

    [RequiresPostgres]
    public async Task FullFlow_CreateEnrollEarnRedeemExpireAdjustDeactivate_OverHttp()
    {
        using var client = AuthenticatedClient();
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var saleId = Guid.NewGuid();
        var tierName = "SILVER-" + suffix;

        try
        {
            var customerId = await CreateCustomerAsync(client, suffix);

            var tier = await client.PostAsJsonAsync("/api/loyalty-tiers", new
            {
                name = tierName,
                minPoints = 100,
                multiplier = 1.5m,
            });
            tier.StatusCode.Should().Be(HttpStatusCode.Created);
            var tierBody = await tier.Content.ReadFromJsonAsync<JsonElement>();
            tierBody.GetProperty("name").GetString().Should().Be(tierName);
            tierBody.GetProperty("multiplier").GetDecimal().Should().Be(1.5m);

            var accountId = await EnrollAsync(client, customerId);

            var earned = await client.PostAsJsonAsync($"/api/loyalty-accounts/{accountId}/earn", new
            {
                points = 120,
                saleId,
            });
            earned.StatusCode.Should().Be(HttpStatusCode.OK);
            var earnedBody = await earned.Content.ReadFromJsonAsync<JsonElement>();
            earnedBody.GetProperty("pointsBalance").GetInt32().Should().Be(120);
            earnedBody.GetProperty("tier").GetString().Should().Be(tierName);

            // Redeeming more than the balance is a 400.
            var overRedeem = await client.PostAsJsonAsync($"/api/loyalty-accounts/{accountId}/redeem", new
            {
                points = 200,
                saleId = (Guid?)null,
            });
            overRedeem.StatusCode.Should().Be(HttpStatusCode.BadRequest);

            var redeemed = await client.PostAsJsonAsync($"/api/loyalty-accounts/{accountId}/redeem", new
            {
                points = 40,
                saleId = (Guid?)null,
            });
            redeemed.StatusCode.Should().Be(HttpStatusCode.OK);
            var redeemedBody = await redeemed.Content.ReadFromJsonAsync<JsonElement>();
            redeemedBody.GetProperty("pointsBalance").GetInt32().Should().Be(80);
            redeemedBody.GetProperty("tier").ValueKind.Should().Be(JsonValueKind.Null);

            var expired = await client.PostAsJsonAsync($"/api/loyalty-accounts/{accountId}/expire", new
            {
                points = 30,
                saleId = (Guid?)null,
            });
            expired.StatusCode.Should().Be(HttpStatusCode.OK);
            var expiredBody = await expired.Content.ReadFromJsonAsync<JsonElement>();
            expiredBody.GetProperty("pointsBalance").GetInt32().Should().Be(50);

            var adjusted = await client.PostAsJsonAsync($"/api/loyalty-accounts/{accountId}/adjust", new
            {
                pointsDelta = 10,
                saleId = (Guid?)null,
            });
            adjusted.StatusCode.Should().Be(HttpStatusCode.OK);
            var adjustedBody = await adjusted.Content.ReadFromJsonAsync<JsonElement>();
            adjustedBody.GetProperty("pointsBalance").GetInt32().Should().Be(60);

            // The transaction ledger: earn, redeem, expire (as ADJUST), adjust.
            var txns = await client.GetAsync($"/api/loyalty-accounts/{accountId}/transactions");
            var txnsBody = await txns.Content.ReadFromJsonAsync<JsonElement>();
            txnsBody.GetProperty("total").GetInt32().Should().Be(4);
            var txnTypes = txnsBody.GetProperty("items").EnumerateArray()
                .Select(i => i.GetProperty("txnType").GetString())
                .ToArray();
            txnTypes.Should().Contain("EARN");
            txnTypes.Should().Contain("REDEEM");
            txnTypes.Should().Contain("ADJUST");
            txnsBody.GetProperty("items").EnumerateArray()
                .First(i => i.GetProperty("txnType").GetString() == "EARN")
                .GetProperty("saleId").GetGuid().Should().Be(saleId);

            var deactivated = await client.PostAsync($"/api/customers/{customerId}/deactivate", null);
            deactivated.StatusCode.Should().Be(HttpStatusCode.OK);
            var deactivatedBody = await deactivated.Content.ReadFromJsonAsync<JsonElement>();
            deactivatedBody.GetProperty("status").GetString().Should().Be("INACTIVE");

            // Points on an INACTIVE customer are refused.
            var earnInactive = await client.PostAsJsonAsync($"/api/loyalty-accounts/{accountId}/earn", new
            {
                points = 10,
                saleId = (Guid?)null,
            });
            earnInactive.StatusCode.Should().Be(HttpStatusCode.BadRequest);

            var reactivated = await client.PostAsync($"/api/customers/{customerId}/activate", null);
            reactivated.StatusCode.Should().Be(HttpStatusCode.OK);
            var reactivatedBody = await reactivated.Content.ReadFromJsonAsync<JsonElement>();
            reactivatedBody.GetProperty("status").GetString().Should().Be("ACTIVE");

            using var db = _fixture.CreateDbContext();
            var outboxRows = await db.OutboxEvents
                .Where(e => e.TenantId == _fixture.TenantId)
                .ToListAsync();
            outboxRows.Should().Contain(e => e.EventType == "CustomerCreated");
            outboxRows.Should().Contain(e => e.EventType == "LoyaltyAccountCreated");
            outboxRows.Should().Contain(e => e.EventType == "LoyaltyPointsEarned");
            outboxRows.Should().Contain(e => e.EventType == "LoyaltyPointsRedeemed");
            outboxRows.Should().Contain(e => e.EventType == "LoyaltyPointsAdjusted");
            outboxRows.Should().Contain(e => e.EventType == "LoyaltyTierChanged");
            outboxRows.Should().OnlyContain(e => e.Status == "PENDING");
        }
        finally
        {
            await DeleteCustomerDataAsync(_fixture.TenantId);
        }
    }

    [RequiresPostgres]
    public async Task AddressFlow_CreateSetDefault_Delete_OverHttp()
    {
        using var client = AuthenticatedClient();
        var suffix = Guid.NewGuid().ToString("N")[..8];

        try
        {
            var customerId = await CreateCustomerAsync(client, suffix);

            var home = await client.PostAsJsonAsync("/api/customer-addresses", new
            {
                customerId,
                addressType = "HOME",
                address = "{\"city\":\"Mumbai\"}",
                isDefault = true,
            });
            home.StatusCode.Should().Be(HttpStatusCode.Created);
            var homeBody = await home.Content.ReadFromJsonAsync<JsonElement>();
            var homeId = homeBody.GetProperty("id").GetGuid();
            homeBody.GetProperty("isDefault").GetBoolean().Should().BeTrue();

            var work = await client.PostAsJsonAsync("/api/customer-addresses", new
            {
                customerId,
                addressType = "WORK",
                address = "{\"city\":\"Pune\"}",
                isDefault = false,
            });
            work.StatusCode.Should().Be(HttpStatusCode.Created);
            var workBody = await work.Content.ReadFromJsonAsync<JsonElement>();
            var workId = workBody.GetProperty("id").GetGuid();
            workBody.GetProperty("isDefault").GetBoolean().Should().BeFalse();

            var setDefault = await client.PostAsync($"/api/customer-addresses/{workId}/set-default", null);
            setDefault.StatusCode.Should().Be(HttpStatusCode.OK);
            var setDefaultBody = await setDefault.Content.ReadFromJsonAsync<JsonElement>();
            setDefaultBody.GetProperty("isDefault").GetBoolean().Should().BeTrue();

            var homeAgain = await client.GetAsync($"/api/customer-addresses/{homeId}");
            var homeAgainBody = await homeAgain.Content.ReadFromJsonAsync<JsonElement>();
            homeAgainBody.GetProperty("isDefault").GetBoolean().Should().BeFalse();

            var updated = await client.PutAsJsonAsync($"/api/customer-addresses/{homeId}", new
            {
                addressType = "HOME",
                address = "{\"city\":\"Thane\"}",
                isDefault = false,
            });
            updated.StatusCode.Should().Be(HttpStatusCode.OK);
            var updatedBody = await updated.Content.ReadFromJsonAsync<JsonElement>();
            updatedBody.GetProperty("address").GetString().Should().Be("{\"city\":\"Thane\"}");

            var deleted = await client.DeleteAsync($"/api/customer-addresses/{homeId}");
            deleted.StatusCode.Should().Be(HttpStatusCode.NoContent);

            var gone = await client.GetAsync($"/api/customer-addresses/{homeId}");
            gone.StatusCode.Should().Be(HttpStatusCode.NotFound);

            // The customer now has an address, so delete is guarded: 409.
            var deleteCustomer = await client.DeleteAsync($"/api/customers/{customerId}");
            deleteCustomer.StatusCode.Should().Be(HttpStatusCode.Conflict);
        }
        finally
        {
            await DeleteCustomerDataAsync(_fixture.TenantId);
        }
    }

    [RequiresPostgres]
    public async Task TierFlow_CreateUpdateDelete_OverHttp()
    {
        using var client = AuthenticatedClient();
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var tierName = "GOLD-" + suffix;

        try
        {
            var created = await client.PostAsJsonAsync("/api/loyalty-tiers", new
            {
                name = tierName,
                minPoints = 500,
                multiplier = 2.0m,
            });
            created.StatusCode.Should().Be(HttpStatusCode.Created);
            var createdBody = await created.Content.ReadFromJsonAsync<JsonElement>();
            var tierId = createdBody.GetProperty("id").GetGuid();
            createdBody.GetProperty("minPoints").GetInt32().Should().Be(500);

            var updated = await client.PutAsJsonAsync($"/api/loyalty-tiers/{tierId}", new
            {
                name = tierName,
                minPoints = 400,
                multiplier = 2.0m,
            });
            updated.StatusCode.Should().Be(HttpStatusCode.OK);
            var updatedBody = await updated.Content.ReadFromJsonAsync<JsonElement>();
            updatedBody.GetProperty("minPoints").GetInt32().Should().Be(400);

            var deleted = await client.DeleteAsync($"/api/loyalty-tiers/{tierId}");
            deleted.StatusCode.Should().Be(HttpStatusCode.NoContent);

            var gone = await client.GetAsync($"/api/loyalty-tiers/{tierId}");
            gone.StatusCode.Should().Be(HttpStatusCode.NotFound);
        }
        finally
        {
            await DeleteCustomerDataAsync(_fixture.TenantId);
        }
    }

    [RequiresPostgres]
    public async Task CreateCustomer_DuplicateCode_Returns409_OverHttp()
    {
        using var client = AuthenticatedClient();
        var suffix = Guid.NewGuid().ToString("N")[..8];

        try
        {
            var first = await client.PostAsJsonAsync("/api/customers", new
            {
                code = "CUST-" + suffix,
                fullName = "Meera Joshi",
                phone = "9876543210",
                email = "meera@example.com",
                identityKeyType = (string?)null,
            });
            first.StatusCode.Should().Be(HttpStatusCode.Created);

            var duplicate = await client.PostAsJsonAsync("/api/customers", new
            {
                code = "CUST-" + suffix,
                fullName = "Arjun Rao",
                phone = (string?)null,
                email = (string?)null,
                identityKeyType = (string?)null,
            });
            duplicate.StatusCode.Should().Be(HttpStatusCode.Conflict);
        }
        finally
        {
            await DeleteCustomerDataAsync(_fixture.TenantId);
        }
    }

    [RequiresPostgres]
    public async Task EnrollTwice_Returns409_OverHttp()
    {
        using var client = AuthenticatedClient();
        var suffix = Guid.NewGuid().ToString("N")[..8];

        try
        {
            var customerId = await CreateCustomerAsync(client, suffix);

            var first = await client.PostAsync($"/api/loyalty-accounts/{customerId}/enroll", null);
            first.StatusCode.Should().Be(HttpStatusCode.Created);

            var second = await client.PostAsync($"/api/loyalty-accounts/{customerId}/enroll", null);
            second.StatusCode.Should().Be(HttpStatusCode.Conflict);
        }
        finally
        {
            await DeleteCustomerDataAsync(_fixture.TenantId);
        }
    }

    // -- helpers ---------------------------------------------------------

    private async Task<Guid> CreateCustomerAsync(HttpClient client, string suffix)
    {
        var created = await client.PostAsJsonAsync("/api/customers", new
        {
            code = "CUST-" + suffix,
            fullName = "Meera Joshi",
            phone = "9876543210",
            email = "meera@example.com",
            identityKeyType = (string?)null,
        });
        created.StatusCode.Should().Be(HttpStatusCode.Created);
        var body = await created.Content.ReadFromJsonAsync<JsonElement>();
        body.GetProperty("status").GetString().Should().Be("ACTIVE");
        body.GetProperty("identityKeyType").GetString().Should().Be("PHONE");
        return body.GetProperty("id").GetGuid();
    }

    private async Task<Guid> EnrollAsync(HttpClient client, Guid customerId)
    {
        var enrolled = await client.PostAsync($"/api/loyalty-accounts/{customerId}/enroll", null);
        enrolled.StatusCode.Should().Be(HttpStatusCode.Created);
        var body = await enrolled.Content.ReadFromJsonAsync<JsonElement>();
        body.GetProperty("pointsBalance").GetInt32().Should().Be(0);
        return body.GetProperty("id").GetGuid();
    }

    private HttpClient AuthenticatedClient()
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue(
                "Bearer", CreateAccessToken("customer.read", "customer.write"));
        return client;
    }

    /// <summary>
    /// Mints a platform JWT the way Identity's JwtTokenService does
    /// (HMAC-SHA256, sub + tenant_id + email + repeated perm claims),
    /// signed with the test key the factory configures the Api to
    /// validate. Customer never mints tokens in production — this is
    /// test-only, mirroring the token Identity issues. The sub claim is
    /// the fixed TestUserId so attribution is deterministic.
    /// </summary>
    private string CreateAccessToken(params string[] permissions)
    {
        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, TestUserId.ToString()),
            new("tenant_id", _fixture.TenantId.ToString()),
            new(JwtRegisteredClaimNames.Email, "test@anaya.local"),
        };
        claims.AddRange(permissions.Select(p => new Claim("perm", p)));

        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(TestSigningKey));
        var credentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);
        var now = DateTime.UtcNow;
        var token = new JwtSecurityToken(
            issuer: TestIssuer,
            audience: TestAudience,
            claims: claims,
            notBefore: now,
            expires: now.AddMinutes(15),
            signingCredentials: credentials);
        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    private static async Task DeleteCustomerDataAsync(Guid tenantId)
    {
        var connectionString = Environment.GetEnvironmentVariable("CUSTOMER_TEST_CONNECTION");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return;
        }

        try
        {
            using var connection = new NpgsqlConnection(connectionString);
            await connection.OpenAsync();

            // FK-safe order: children first, parents last.
            string[] tables =
            {
                "loyalty_transactions",
                "customer_addresses",
                "loyalty_accounts",
                "loyalty_tiers",
                "customers",
                "outbox_events",
                "inbox_events",
            };

            foreach (var table in tables)
            {
                try
                {
                    using var command = new NpgsqlCommand(
                        $"DELETE FROM customer.{table} WHERE tenant_id = @t", connection);
                    command.Parameters.AddWithValue("t", tenantId);
                    await command.ExecuteNonQueryAsync();
                }
                catch
                {
                    // Best effort: one table failing must not block the rest.
                }
            }
        }
        catch
        {
            // Best effort cleanup: never fail the test run from here.
        }
    }

    private sealed class CustomerApiFactory : WebApplicationFactory<Program>
    {
        private readonly TestFixture _fixture;

        public CustomerApiFactory(TestFixture fixture)
        {
            _fixture = fixture;
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.ConfigureAppConfiguration((_, config) =>
            {
                var overrides = new Dictionary<string, string?>
                {
                    ["Tenancy:DefaultTenantId"] = _fixture.TenantId.ToString(),
                    ["Jwt:SigningKey"] = TestSigningKey,
                    ["Jwt:Issuer"] = TestIssuer,
                    ["Jwt:Audience"] = TestAudience,
                    ["Jwt:AccessTokenMinutes"] = "15",
                    ["Jwt:RefreshTokenDays"] = "7",
                };

                var connectionString =
                    Environment.GetEnvironmentVariable("CUSTOMER_TEST_CONNECTION");
                if (!string.IsNullOrWhiteSpace(connectionString))
                {
                    overrides["ConnectionStrings:Customer"] = connectionString;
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
                    ["ConnectionStrings:Customer"] =
                        "Host=127.0.0.1;Port=1;Database=anaya_customer;Username=postgres;Password=<redacted>",
                    ["Tenancy:DefaultTenantId"] = Guid.NewGuid().ToString(),
                    ["Jwt:SigningKey"] = TestSigningKey,
                    ["Jwt:Issuer"] = TestIssuer,
                    ["Jwt:Audience"] = TestAudience,
                    ["Jwt:AccessTokenMinutes"] = "15",
                    ["Jwt:RefreshTokenDays"] = "7",
                });
            });
        }
    }
}
