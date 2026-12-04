using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Anaya.Reporting.Infrastructure;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.IdentityModel.Tokens;
using MongoDB.Driver;
using Xunit;

namespace Anaya.Reporting.Tests;

/// <summary>
/// HTTP-level tests for the Reporting API (port 5016) via
/// <see cref="WebApplicationFactory{TEntryPoint}"/>.
/// <list type="bullet">
/// <item><description>/health → 200 always; /health/ready → 503 without Mongo (unreachable factory).</description></item>
/// <item><description>Anonymous → 401 on every protected route; a token with only <c>reporting.read</c> → 403 on writes.</description></item>
/// <item><description>Invalid body → 400.</description></item>
/// <item><description>DB-gated full flow over HTTP: seed (via GET /api/kpi-definitions, total 52) → sale aggregate (via the consumer, not HTTP — Reporting has no write endpoint for KPI values) → KPI value read → recompute report → snapshot → dashboard → dashlet → get-dashboard-with-dashlets. The exact request bodies proven here are the source for the exit check.</description></item>
/// </list>
/// The sale in the flow is written through the consumer handler over the
/// same Mongo the API reads, the way the real POS consumer does it at
/// runtime — the API deliberately has no endpoint that invents KPI
/// values (REPORTING_DESIGN_SPEC.md §3).
/// </summary>
public sealed class ReportingApiTests : IClassFixture<TestFixture>, IDisposable
{
    private const string TestSigningKey = "test-signing-key-that-is-long-enough-0123456789";
    private const string TestIssuer = "anaya-test";
    private const string TestAudience = "anaya-test";

    // Fixed acting user: the token sub claim is the acting user's id.
    private static readonly Guid TestUserId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly DateTimeOffset Day = new(2026, 12, 4, 10, 0, 0, TimeSpan.Zero);
    private const string DayKey = "2026-12-04";

    private readonly TestFixture _fixture;
    private readonly ReportingApiFactory _factory;

    public ReportingApiTests(TestFixture fixture)
    {
        _fixture = fixture;
        _factory = new ReportingApiFactory(fixture);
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
    public async Task GetHealthReady_WithoutMongo_Returns503()
    {
        using var factory = new UnreachableMongoFactory();
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/health/ready");

        response.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
    }

    [Fact]
    public async Task Anonymous_ListKpiDefinitions_Returns401()
    {
        using var client = _factory.CreateClient();

        var response = await client.GetAsync("/api/kpi-definitions");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Anonymous_GetDashboard_Returns401()
    {
        using var client = _factory.CreateClient();

        var response = await client.GetAsync($"/api/dashboards/{Guid.NewGuid()}");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task ReadOnlyToken_CreateDashboard_Returns403()
    {
        using var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", CreateAccessToken("reporting.read"));

        var response = await client.PostAsJsonAsync("/api/dashboards", new
        {
            name = "Daily sales",
            ownerType = "ROLE",
            ownerId = "CASHIER",
            isDefault = true,
        });

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task CreateDashboard_InvalidBody_Returns400()
    {
        using var client = AuthenticatedClient();

        var response = await client.PostAsJsonAsync("/api/dashboards", new
        {
            name = "",
            ownerType = "ROLE",
            ownerId = "CASHIER",
            isDefault = true,
        });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task CreateDashboard_UnknownOwnerType_Returns400()
    {
        using var client = AuthenticatedClient();

        var response = await client.PostAsJsonAsync("/api/dashboards", new
        {
            name = "Daily sales",
            ownerType = "TEAM",
            ownerId = "CASHIER",
            isDefault = false,
        });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task AddDashlet_BothKpiIdsAndReportId_Returns400()
    {
        using var client = AuthenticatedClient();

        var dashboardId = await CreateDashboardAsync(client);
        var response = await client.PostAsJsonAsync($"/api/dashboards/{dashboardId}/dashlets",
            new
            {
                title = "Confused dashlet",
                chartType = "KPI_CARD",
                kpiIds = new[] { "K01" },
                reportId = "R01",
                dimensions = new
                {
                    storeId = (Guid?)null,
                    categoryId = (Guid?)null,
                    skuId = (Guid?)null,
                    cashierId = (Guid?)null,
                    supplierId = (Guid?)null,
                    channel = (string?)null,
                },
                filters = (string?)null,
                position = new { x = 0, y = 0, w = 2, h = 1 },
            });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [RequiresMongo]
    public async Task FullFlow_SeedToSnapshotToDashboard_OverHttp()
    {
        using var client = AuthenticatedClient();

        // 1. The seed runs on first read: 52 KPI definitions, 24 reports.
        var kpis = await client.GetAsync("/api/kpi-definitions?page=1&pageSize=100");
        kpis.StatusCode.Should().Be(HttpStatusCode.OK);
        var kpisBody = await kpis.Content.ReadFromJsonAsync<JsonElement>();
        kpisBody.GetProperty("total").GetInt32().Should().Be(52);
        var reports = await client.GetAsync("/api/report-definitions?page=1&pageSize=100");
        reports.StatusCode.Should().Be(HttpStatusCode.OK);
        var reportsBody = await reports.Content.ReadFromJsonAsync<JsonElement>();
        reportsBody.GetProperty("total").GetInt32().Should().Be(24);

        // 2. A sale lands through the POS consumer (the real ingestion path:
        //    no HTTP endpoint writes KPI values).
        var storeId = Guid.NewGuid();
        await WriteSaleThroughConsumerAsync(storeId);

        // 3. The KPI value is readable over HTTP.
        var value = await client.GetAsync(
            $"/api/kpi-values/K01/{DayKey}?storeId={storeId}");
        value.StatusCode.Should().Be(HttpStatusCode.OK);
        var valueBody = await value.Content.ReadFromJsonAsync<JsonElement>();
        valueBody.GetProperty("value").GetDecimal().Should().Be(330m);
        valueBody.GetProperty("components").GetProperty("netSales").GetDecimal().Should().Be(330m);

        // 4. Recompute the Daily Sales report R01 for the same day/store.
        var recompute = await client.PostAsJsonAsync("/api/report-snapshots/recompute", new
        {
            reportId = "R01",
            period = DayKey,
            dimensions = new
            {
                storeId,
                categoryId = (Guid?)null,
                skuId = (Guid?)null,
                cashierId = (Guid?)null,
                supplierId = (Guid?)null,
                channel = (string?)null,
            },
        });
        recompute.StatusCode.Should().Be(HttpStatusCode.Created);
        var recomputeBody = await recompute.Content.ReadFromJsonAsync<JsonElement>();
        recomputeBody.GetProperty("status").GetString().Should().Be("CURRENT");
        recomputeBody.GetProperty("values").GetProperty("K01").GetDecimal().Should().Be(330m);
        var snapshotId = recomputeBody.GetProperty("id").GetGuid();

        // 5. The snapshot is readable by id and in the list.
        var byId = await client.GetAsync($"/api/report-snapshots/{snapshotId}");
        byId.StatusCode.Should().Be(HttpStatusCode.OK);
        var list = await client.GetAsync(
            $"/api/report-snapshots?reportId=R01&period={DayKey}&page=1&pageSize=20");
        list.StatusCode.Should().Be(HttpStatusCode.OK);
        var listBody = await list.Content.ReadFromJsonAsync<JsonElement>();
        listBody.GetProperty("total").GetInt32().Should().Be(1);

        // 6. Dashboard + dashlet over HTTP.
        var dashboardId = await CreateDashboardAsync(client);
        var dashlet = await client.PostAsJsonAsync($"/api/dashboards/{dashboardId}/dashlets",
            new
            {
                title = "Net sales today",
                chartType = "KPI_CARD",
                kpiIds = new[] { "K01" },
                reportId = (string?)null,
                dimensions = new
                {
                    storeId,
                    categoryId = (Guid?)null,
                    skuId = (Guid?)null,
                    cashierId = (Guid?)null,
                    supplierId = (Guid?)null,
                    channel = (string?)null,
                },
                filters = (string?)null,
                position = new { x = 0, y = 0, w = 2, h = 1 },
            });
        dashlet.StatusCode.Should().Be(HttpStatusCode.Created);
        var dashletBody = await dashlet.Content.ReadFromJsonAsync<JsonElement>();
        dashletBody.GetProperty("title").GetString().Should().Be("Net sales today");
        dashletBody.GetProperty("chartType").GetString().Should().Be("KPI_CARD");

        // 7. One call returns the dashboard with its dashlets in position order.
        var withDashlets = await client.GetAsync($"/api/dashboards/{dashboardId}/with-dashlets");
        withDashlets.StatusCode.Should().Be(HttpStatusCode.OK);
        var withDashletsBody = await withDashlets.Content.ReadFromJsonAsync<JsonElement>();
        withDashletsBody.GetProperty("name").GetString().Should().Be("Daily sales");
        withDashletsBody.GetProperty("dashlets").GetArrayLength().Should().Be(1);

        // 8. The outbox rows for the three emitted events are in Mongo.
        await AssertOutboxContainsAsync("DashboardCreated", "DashletAdded", "ReportSnapshotComputed");
    }

    [RequiresMongo]
    public async Task GetKpiValue_MissingRow_Returns404()
    {
        using var client = AuthenticatedClient();

        var response = await client.GetAsync($"/api/kpi-values/K01/{DayKey}?storeId={Guid.NewGuid()}");

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [RequiresMongo]
    public async Task RecomputeReport_UnknownReport_Returns404()
    {
        using var client = AuthenticatedClient();

        var response = await client.PostAsJsonAsync("/api/report-snapshots/recompute", new
        {
            reportId = "R99",
            period = DayKey,
            dimensions = new
            {
                storeId = (Guid?)null,
                categoryId = (Guid?)null,
                skuId = (Guid?)null,
                cashierId = (Guid?)null,
                supplierId = (Guid?)null,
                channel = (string?)null,
            },
        });

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [RequiresMongo]
    public async Task DeleteDashboard_OtherUser_UserOwned_Returns403()
    {
        using var client = AuthenticatedClient();

        var dashboardId = await CreateDashboardAsync(client, ownerType: "USER");

        // A different user id (different sub) cannot delete a USER dashboard.
        using var other = _factory.CreateClient();
        other.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", CreateAccessToken(
                Guid.NewGuid(), "reporting.read", "reporting.write"));

        var response = await other.DeleteAsync($"/api/dashboards/{dashboardId}");

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    // -- helpers -----------------------------------------------------------

    private HttpClient AuthenticatedClient()
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue(
                "Bearer", CreateAccessToken("reporting.read", "reporting.write"));
        return client;
    }

    private async Task<Guid> CreateDashboardAsync(HttpClient client, string ownerType = "ROLE")
    {
        var response = await client.PostAsJsonAsync("/api/dashboards", new
        {
            name = "Daily sales",
            ownerType,
            ownerId = ownerType == "USER" ? TestUserId.ToString() : "CASHIER",
            isDefault = true,
        });
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return body.GetProperty("id").GetGuid();
    }

    /// <summary>
    /// Writes one POS sale through the real consumer over the test Mongo —
    /// the same path the POS service's outbox relay takes at runtime.
    /// Grand total 330 (Colgate ₹99 demo scale is not used here; the
    /// figure is the test's own), one SKU × 1 and another × 2.
    /// </summary>
    private async Task WriteSaleThroughConsumerAsync(Guid storeId)
    {
        var connectionString = Environment.GetEnvironmentVariable("REPORTING_TEST_CONNECTION")
            ?? throw new InvalidOperationException("REPORTING_TEST_CONNECTION is not set.");
        var client = new MongoClient(connectionString);
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Reporting"] = connectionString,
            })
            .Build();
        var db = new ReportingDbContext(client, config);
        var tenant = new Anaya.Shared.Kernel.FixedTenantProvider(_fixture.TenantId);
        var valueRepo = new Anaya.Reporting.Infrastructure.Repositories.KpiValueRepository(db, tenant);
        var reportRepo = new Anaya.Reporting.Infrastructure.Repositories.ReportDefinitionRepository(db, tenant);
        var snapshotRepo = new Anaya.Reporting.Infrastructure.Repositories.ReportSnapshotRepository(db, tenant);
        var updater = new Anaya.Reporting.Application.Services.KpiValueUpdater(valueRepo, snapshotRepo, reportRepo);
        var inbox = new Anaya.Reporting.Infrastructure.Repositories.MongoInboxStore(db);
        var handler = new Anaya.Reporting.Application.Consumers.PosSaleCompletedHandler(
            inbox, updater, db);

        var sale = new Anaya.Shared.Contracts.PosSaleCompleted(_fixture.TenantId,
            Guid.NewGuid(), "INV-1", storeId, Guid.NewGuid(), Guid.NewGuid(), 330m,
            new[]
            {
                new Anaya.Shared.Contracts.PosSaleLineItem(Guid.NewGuid(), 1m, null),
                new Anaya.Shared.Contracts.PosSaleLineItem(Guid.NewGuid(), 2m, null),
            }, Day);
        var result = await handler.HandleAsync(sale, CancellationToken.None);
        result.IsSuccess.Should().BeTrue();
    }

    private async Task AssertOutboxContainsAsync(params string[] eventTypes)
    {
        var connectionString = Environment.GetEnvironmentVariable("REPORTING_TEST_CONNECTION")
            ?? throw new InvalidOperationException("REPORTING_TEST_CONNECTION is not set.");
        var client = new MongoClient(connectionString);
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Reporting"] = connectionString,
            })
            .Build();
        var db = new ReportingDbContext(client, config);
        var rows = await db.OutboxEvents
            .Find(Builders<Anaya.Shared.Kernel.OutboxEvent>.Filter.Eq(e => e.TenantId, _fixture.TenantId))
            .ToListAsync();
        foreach (var eventType in eventTypes)
        {
            rows.Should().Contain(e => e.EventType == eventType,
                $"the flow must emit {eventType}");
        }
    }

    /// <summary>
    /// Mints a platform JWT the way Identity's JwtTokenService does
    /// (HMAC-SHA256, sub + tenant_id + email + repeated perm claims),
    /// signed with the test key the factory configures the Api to
    /// validate. Reporting never mints tokens in production — this is
    /// test-only, mirroring the token Identity issues. The sub claim is
    /// the fixed TestUserId so attribution is deterministic.
    /// </summary>
    private string CreateAccessToken(params string[] permissions) =>
        CreateAccessToken(userId: TestUserId, permissions);

    private string CreateAccessToken(Guid userId, params string[] permissions)
    {
        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, userId.ToString()),
            new("tenant_id", _fixture.TenantId.ToString()),
            new(JwtRegisteredClaimNames.Email, "test@anaya.local"),
        };
        claims.AddRange(permissions.Select(p => new Claim("perm", p)));

        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(TestSigningKey));
        var credentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);
        var now = DateTime.UtcNow;
        var token = new System.IdentityModel.Tokens.Jwt.JwtSecurityToken(
            issuer: TestIssuer,
            audience: TestAudience,
            claims: claims,
            notBefore: now,
            expires: now.AddMinutes(15),
            signingCredentials: credentials);
        return new System.IdentityModel.Tokens.Jwt.JwtSecurityTokenHandler().WriteToken(token);
    }

    private sealed class ReportingApiFactory : WebApplicationFactory<Program>
    {
        private readonly TestFixture _fixture;

        public ReportingApiFactory(TestFixture fixture)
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
                    Environment.GetEnvironmentVariable("REPORTING_TEST_CONNECTION");
                if (!string.IsNullOrWhiteSpace(connectionString))
                {
                    overrides["ConnectionStrings:Reporting"] = connectionString;
                }

                config.AddInMemoryCollection(overrides);
            });
        }
    }

    /// <summary>
    /// The same app pointed at a Mongo that can never answer
    /// (loopback port 1 refuses immediately), so /health/ready must
    /// report 503. No real Mongo needed.
    /// </summary>
    private sealed class UnreachableMongoFactory : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.ConfigureAppConfiguration((_, config) =>
            {
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ConnectionStrings:Reporting"] =
                        "mongodb://127.0.0.1:1/anaya_reporting?serverSelectionTimeoutMS=2000",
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
