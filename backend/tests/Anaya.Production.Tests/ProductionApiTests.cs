// Dependency: WebApplicationFactory<Program> needs the Production API's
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
using Anaya.Production.Infrastructure;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.IdentityModel.Tokens;
using Npgsql;
using Xunit;

namespace Anaya.Production.Tests;

/// <summary>
/// End-to-end HTTP tests for the Production API, running the real
/// application in memory against a real PostgreSQL database. Auth is
/// ENFORCED (blueprint §8: JWT bearer <redacted> + a fallback policy
/// requiring an authenticated user on every controller; [AllowAnonymous]
/// only on /health and /health/ready). Tests mint their own platform JWTs
/// with the test signing key — the same key/issuer/audience the Api
/// validates — so no Identity service or Keycloak is needed: Production
/// only validates Identity's tokens, it never logs anyone in.
///
/// The API is pointed at the test database and the fixture tenant by
/// overriding the app's configuration in memory:
///   ConnectionStrings:Production = PRODUCTION_TEST_CONNECTION (only when set)
///   Tenancy:DefaultTenantId      = fixture TenantId
///   Jwt:SigningKey/Issuer/Audience/AccessTokenMinutes/RefreshTokenDays
///     = fixed test values (a signing key of 32+ chars, so startup's
///     fail-fast key check passes without depending on appsettings files).
/// Tokens carry a tenant_id claim equal to the fixture tenant id, so the
/// HttpContextTenantProvider stamps every row with it and the fixture
/// cleanup (plus DeleteProductionDataAsync below) can remove them. The
/// token's sub claim is a fixed Guid.
///
/// VERIFIED endpoint surface (read from Anaya.Production.Api on
/// 2026-12-04 — controllers declare their own explicit routes so the
/// hyphenated paths stay stable):
///   GET  /api/boms, /api/work-centres, /api/work-orders,
///        /api/raw-material-issues, /api/production-receipts,
///        /api/qc-inspections, /api/by-products, /api/scrap-records,
///        /api/subcontractors, /api/subcontract-orders,
///        /api/production-costs → 200, body { items, page, pageSize,
///        total } (production.read)
///   GET  /api/boms/{id}, /api/work-centres/{id}, /api/work-orders/{id},
///        ... → 200 (production.read)
///   GET  /api/boms/active?fgSkuId={guid} → 200 (production.read)
///   GET  /api/boms/{id}/lines → 200 (production.read)
///   GET  /api/production-costs/by-work-order/{woId} → 200 (production.read)
///   POST /api/boms, /api/work-centres, /api/work-orders,
///        /api/raw-material-issues, /api/production-receipts,
///        /api/qc-inspections, /api/by-products, /api/scrap-records,
///        /api/subcontractors, /api/subcontract-orders,
///        /api/production-costs → 201, body is the response DTO
///        (production.write)
///   PUT  /api/work-centres/{id}, /api/production-costs/{id} → 200
///        (production.write)
///   POST /api/boms/{id}/lines → 200, body is the BomResponse
///        (production.write)
///   DELETE /api/boms/{id}/lines/{lineId} → 200, body is the BomResponse
///        (production.write)
///   POST /api/boms/{id}/activate, /archive → 200 (production.write)
///   POST /api/work-orders/{id}/release, /start, /submit-for-qc,
///        /complete, /close, /cancel → 200 (production.write)
///   POST /api/subcontractors/{id}/activate, /deactivate → 200;
///        DELETE /api/subcontractors/{id} → 204 (production.write)
///   DELETE /api/work-centres/{id} → 204 (production.write)
///   POST /api/subcontract-orders/{id}/send, /mark-received, /close,
///        /cancel → 200 (production.write)
///   Status mapping: validation → 400, not_found → 404, conflict → 409,
///   missing/invalid token → 401, authenticated but lacking the
///   permission → 403.
///   Request bodies are the *Request records, camelCase JSON, exactly as
///   the exit-check Swagger flow sends them.
/// Tests that touch data need PostgreSQL — see
/// <see cref="RequiresPostgresAttribute"/> and tests/README.md. The health
/// and anonymous/forbidden tests need no database: auth runs before any
/// handler touches it.
/// </summary>
public sealed class ProductionApiTests : IClassFixture<TestFixture>, IDisposable
{
    private const string TestSigningKey = "test-signing-key-that-is-long-enough-0123456789";
    private const string TestIssuer = "anaya-test";
    private const string TestAudience = "anaya-test";

    // Fixed acting user: the token sub claim is the acting user's id.
    private static readonly Guid TestUserId = Guid.Parse("11111111-1111-1111-1111-111111111111");

    private readonly TestFixture _fixture;
    private readonly ProductionApiFactory _factory;

    public ProductionApiTests(TestFixture fixture)
    {
        _fixture = fixture;
        _factory = new ProductionApiFactory(fixture);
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
    public async Task Anonymous_ListBoms_Returns401()
    {
        using var client = _factory.CreateClient();

        var response = await client.GetAsync("/api/boms");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Anonymous_ListWorkOrders_Returns401()
    {
        using var client = _factory.CreateClient();

        var response = await client.GetAsync("/api/work-orders");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task ReadOnlyToken_CreateBom_Returns403()
    {
        using var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", CreateAccessToken("production.read"));

        var response = await client.PostAsJsonAsync("/api/boms", new
        {
            fgSkuId = Guid.NewGuid(),
            version = 1,
            effectiveFrom = (string?)null,
            lines = new[]
            {
                new { rawSkuId = Guid.NewGuid(), uomId = (Guid?)null, qtyPerUnit = 1m, scrapPct = (decimal?)null },
            },
        });

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task CreateBom_InvalidBody_Returns400()
    {
        using var client = AuthenticatedClient();

        // Lines must not be empty — validation fails before any handler
        // touches the database.
        var response = await client.PostAsJsonAsync("/api/boms", new
        {
            fgSkuId = Guid.NewGuid(),
            version = 1,
            effectiveFrom = (string?)null,
            lines = Array.Empty<object>(),
        });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [RequiresPostgres]
    public async Task GetBom_UnknownId_Returns404()
    {
        using var client = AuthenticatedClient();

        try
        {
            var response = await client.GetAsync($"/api/boms/{Guid.NewGuid()}");

            response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        }
        finally
        {
            await DeleteProductionDataAsync(_fixture.TenantId);
        }
    }

    [RequiresPostgres]
    public async Task FullFlow_BomToReceipt_Returns201s_AndWrongStateTransition_Returns400()
    {
        using var client = AuthenticatedClient();
        var fgSkuId = Guid.NewGuid();
        var rawSkuId = Guid.NewGuid();

        try
        {
            // BOM → activate.
            var bomResponse = await client.PostAsJsonAsync("/api/boms", new
            {
                fgSkuId,
                version = 1,
                effectiveFrom = (string?)null,
                lines = new[]
                {
                    new { rawSkuId, uomId = (Guid?)null, qtyPerUnit = 1m, scrapPct = (decimal?)0m },
                },
            });
            bomResponse.StatusCode.Should().Be(HttpStatusCode.Created);
            var bom = await bomResponse.Content.ReadFromJsonAsync<JsonElement>();
            var bomId = bom.GetProperty("id").GetGuid();

            var activated = await client.PostAsync($"/api/boms/{bomId}/activate", null);
            activated.StatusCode.Should().Be(HttpStatusCode.OK);
            var activatedBody = await activated.Content.ReadFromJsonAsync<JsonElement>();
            activatedBody.GetProperty("status").GetString().Should().Be("ACTIVE");

            // Work order → release.
            var orderResponse = await client.PostAsJsonAsync("/api/work-orders", new
            {
                woNumber = "WO-3001",
                bomId,
                fgSkuId,
                storeId = Guid.NewGuid(),
                qtyPlanned = 5m,
                plannedStart = DateTimeOffset.UtcNow.Date,
                plannedEnd = (DateTimeOffset?)null,
                idempotencyKey = (string?)null,
            });
            orderResponse.StatusCode.Should().Be(HttpStatusCode.Created);
            var order = await orderResponse.Content.ReadFromJsonAsync<JsonElement>();
            var woId = order.GetProperty("id").GetGuid();

            var released = await client.PostAsync($"/api/work-orders/{woId}/release", null);
            released.StatusCode.Should().Be(HttpStatusCode.OK);

            // Issue materials — the first issue starts the order.
            var issued = await client.PostAsJsonAsync("/api/raw-material-issues", new
            {
                woId,
                rawSkuId,
                qtyIssued = 5m,
                issuedBy = (Guid?)null,
            });
            issued.StatusCode.Should().Be(HttpStatusCode.Created);

            var afterIssue = await client.GetAsync($"/api/work-orders/{woId}");
            afterIssue.StatusCode.Should().Be(HttpStatusCode.OK);
            var afterIssueBody = await afterIssue.Content.ReadFromJsonAsync<JsonElement>();
            afterIssueBody.GetProperty("status").GetString().Should().Be("IN_PROGRESS");

            // QC → receipt.
            var submitted = await client.PostAsync($"/api/work-orders/{woId}/submit-for-qc", null);
            submitted.StatusCode.Should().Be(HttpStatusCode.OK);

            var qc = await client.PostAsJsonAsync("/api/qc-inspections", new
            {
                referenceType = "WORK_ORDER",
                referenceId = woId,
                inspector = (Guid?)null,
                result = "PASS",
                remarks = (string?)null,
            });
            qc.StatusCode.Should().Be(HttpStatusCode.Created);

            var receipt = await client.PostAsJsonAsync("/api/production-receipts", new
            {
                woId,
                fgSkuId,
                qtyReceived = 5m,
                batchId = (Guid?)null,
            });
            receipt.StatusCode.Should().Be(HttpStatusCode.Created);
            var receiptBody = await receipt.Content.ReadFromJsonAsync<JsonElement>();
            var receiptId = receiptBody.GetProperty("id").GetGuid();

            var afterReceipt = await client.GetAsync($"/api/work-orders/{woId}");
            var afterReceiptBody = await afterReceipt.Content.ReadFromJsonAsync<JsonElement>();
            afterReceiptBody.GetProperty("qtyProduced").GetDecimal().Should().Be(5m);

            // Complete, then a wrong-state transition must fail.
            var completed = await client.PostAsync($"/api/work-orders/{woId}/complete", null);
            completed.StatusCode.Should().Be(HttpStatusCode.OK);
            var completedBody = await completed.Content.ReadFromJsonAsync<JsonElement>();
            completedBody.GetProperty("status").GetString().Should().Be("COMPLETED");

            var wrongState = await client.PostAsync($"/api/work-orders/{woId}/start", null);
            wrongState.StatusCode.Should().Be(HttpStatusCode.BadRequest);

            // The receipt posted its outbox row with the receipt's real id.
            using var db = _fixture.CreateDbContext();
            var outboxRow = await db.OutboxEvents.FirstOrDefaultAsync(
                e => e.AggregateId == receiptId && e.EventType == "ProductionReceiptPosted");
            outboxRow.Should().NotBeNull();
            outboxRow!.Status.Should().Be("PENDING");
        }
        finally
        {
            await DeleteProductionDataAsync(_fixture.TenantId);
        }
    }

    // -- helpers ---------------------------------------------------------

    private HttpClient AuthenticatedClient()
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue(
                "Bearer", CreateAccessToken("production.read", "production.write"));
        return client;
    }

    /// <summary>
    /// Mints a platform JWT the way Identity's JwtTokenService does
    /// (HMAC-SHA256, sub + tenant_id + email + repeated perm claims),
    /// signed with the test key the factory configures the Api to
    /// validate. Production never mints tokens in production — this is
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

    private static async Task DeleteProductionDataAsync(Guid tenantId)
    {
        var connectionString = Environment.GetEnvironmentVariable("PRODUCTION_TEST_CONNECTION");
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
                "subcontract_orders",
                "production_costs",
                "scrap_records",
                "by_products",
                "qc_inspections",
                "production_receipts",
                "raw_material_issues",
                "work_orders",
                "bom_lines",
                "boms",
                "work_centres",
                "subcontractors",
                "outbox_events",
                "inbox_events",
            };

            foreach (var table in tables)
            {
                try
                {
                    using var command = new NpgsqlCommand(
                        $"DELETE FROM production.{table} WHERE tenant_id = @t", connection);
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

    private sealed class ProductionApiFactory : WebApplicationFactory<Program>
    {
        private readonly TestFixture _fixture;

        public ProductionApiFactory(TestFixture fixture)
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
                    Environment.GetEnvironmentVariable("PRODUCTION_TEST_CONNECTION");
                if (!string.IsNullOrWhiteSpace(connectionString))
                {
                    overrides["ConnectionStrings:Production"] = connectionString;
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
                    ["ConnectionStrings:Production"] =
                        "Host=127.0.0.1;Port=1;Database=anaya_production;Username=postgres;Password=<redacted>",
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
