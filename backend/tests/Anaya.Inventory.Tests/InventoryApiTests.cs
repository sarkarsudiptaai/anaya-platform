// Dependency: WebApplicationFactory<Program> needs the Inventory API's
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
using Anaya.Inventory.Application.Services;
using Anaya.Inventory.Infrastructure.Repositories;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.IdentityModel.Tokens;
using Npgsql;
using Xunit;

namespace Anaya.Inventory.Tests;

/// <summary>
/// End-to-end HTTP tests for the Inventory API, running the real
/// application in memory against a real PostgreSQL database. Auth is
/// ENFORCED (blueprint §8: JWT bearer + a fallback policy requiring an
/// authenticated user on every controller; [AllowAnonymous] only on
/// /health and /health/ready). Tests mint their own platform JWTs with
/// the test signing key — the same key/issuer/audience the Api
/// validates — so no Identity service or Keycloak is needed: Inventory
/// only validates Identity's tokens, it never logs anyone in.
///
/// The API is pointed at the test database and the fixture tenant by
/// overriding the app's configuration in memory:
///   ConnectionStrings:Inventory = INVENTORY_TEST_CONNECTION (only when set)
///   Tenancy:DefaultTenantId     = fixture TenantId
///   Jwt:SigningKey/Issuer/Audience/AccessTokenMinutes/RefreshTokenDays
///     = fixed test values (a signing key of 32+ chars, so startup's
///     fail-fast key check passes without depending on appsettings files).
/// Tokens carry a tenant_id claim equal to the fixture tenant id, so the
/// HttpContextTenantProvider stamps every row with it and the fixture
/// cleanup (plus DeleteInventoryDataAsync below) can remove them. The
/// token's sub claim is a fixed Guid.
///
/// There is no HTTP stock-receipt endpoint — stock arrives through the
/// Procurement/Production consumers, never through the API — so the
/// full-flow test seeds its opening stock through the fixture DbContext
/// (the same StockPostingService a GRN consumer uses), then drives the
/// rest over HTTP: reserve → allocate → transfer → cycle count.
///
/// VERIFIED endpoint surface (read from Anaya.Inventory.Api on
/// 2026-12-04 — controllers declare their own explicit routes):
///   GET  /api/batches, /api/stock-balances, /api/reservations,
///        /api/allocations, /api/adjustments, /api/cycle-counts,
///        /api/ledger, /api/reason-codes → 200, body { items, page,
///        pageSize, total } (inventory.read)
///   GET  /api/batches/{id}, /api/reservations/{id},
///        /api/allocations/{id}, /api/adjustments/{id},
///        /api/cycle-counts/{id}, /api/ledger/{id},
///        /api/reason-codes/{id} → 200 (inventory.read)
///   GET  /api/stock-balances/{skuId}/{storeId} → 200 (inventory.read)
///   GET  /api/stock-balances/atp?skuId={guid}&amp;storeId={guid} → 200
///        (inventory.read)
///   GET  /api/cycle-counts/{id}/lines → 200 (inventory.read)
///   POST /api/batches, /api/reservations, /api/allocations,
///        /api/adjustments, /api/cycle-counts, /api/reason-codes → 201,
///        body is the response DTO (inventory.write)
///   POST /api/stock/transfer, /api/stock/quarantine,
///        /api/stock/release-quarantine, /api/stock/dispose-quarantined
///        → 200, body is the balance / transfer response
///        (inventory.write)
///   POST /api/batches/{id}/status → 200 (inventory.write)
///   POST /api/reservations/{id}/consume, /release → 200;
///        /api/reservations/expire → 200 (inventory.write)
///   POST /api/allocations/{id}/approve, /complete, /cancel → 200
///        (inventory.write)
///   POST /api/adjustments/{id}/submit-for-approval, /approve,
///        /reject, /post → 200 (inventory.write)
///   POST /api/cycle-counts/{id}/lines → 200, body is the line response;
///        /start, /complete, /post → 200 (inventory.write)
///   PUT  /api/reason-codes/{id} → 200 (inventory.write)
///   DELETE /api/batches/{id}, /api/reason-codes/{id} → 204
///        (inventory.write)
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
public sealed class InventoryApiTests : IClassFixture<TestFixture>, IDisposable
{
    private const string TestSigningKey = "test-signing-key-that-is-long-enough-0123456789";
    private const string TestIssuer = "anaya-test";
    private const string TestAudience = "anaya-test";

    // Fixed acting user: the token sub claim is the acting user's id.
    private static readonly Guid TestUserId = Guid.Parse("11111111-1111-1111-1111-111111111111");

    private readonly TestFixture _fixture;
    private readonly InventoryApiFactory _factory;

    public InventoryApiTests(TestFixture fixture)
    {
        _fixture = fixture;
        _factory = new InventoryApiFactory(fixture);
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
    public async Task Anonymous_ListStockBalances_Returns401()
    {
        using var client = _factory.CreateClient();

        var response = await client.GetAsync("/api/stock-balances");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Anonymous_ListReservations_Returns401()
    {
        using var client = _factory.CreateClient();

        var response = await client.GetAsync("/api/reservations");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task ReadOnlyToken_CreateReservation_Returns403()
    {
        using var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", CreateAccessToken("inventory.read"));

        var response = await client.PostAsJsonAsync("/api/reservations", new
        {
            skuId = Guid.NewGuid(),
            storeId = Guid.NewGuid(),
            sourceType = "POS",
            sourceId = Guid.NewGuid(),
            qty = 1m,
            expiresAt = (DateTimeOffset?)null,
        });

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task CreateReservation_InvalidBody_Returns400()
    {
        using var client = AuthenticatedClient();

        // Qty must be > 0 — validation fails before any handler touches
        // the database.
        var response = await client.PostAsJsonAsync("/api/reservations", new
        {
            skuId = Guid.NewGuid(),
            storeId = Guid.NewGuid(),
            sourceType = "POS",
            sourceId = Guid.NewGuid(),
            qty = 0m,
            expiresAt = (DateTimeOffset?)null,
        });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [RequiresPostgres]
    public async Task GetStockBalance_UnknownId_Returns404()
    {
        using var client = AuthenticatedClient();

        try
        {
            var response = await client.GetAsync(
                $"/api/stock-balances/{Guid.NewGuid()}/{Guid.NewGuid()}");

            response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        }
        finally
        {
            await DeleteInventoryDataAsync(_fixture.TenantId);
        }
    }

    [RequiresPostgres]
    public async Task FullFlow_ReceiveReserveAllocateTransferCycleCount_Returns201s_AndWrongState_Returns400()
    {
        using var client = AuthenticatedClient();
        var skuId = Guid.NewGuid();
        var storeA = Guid.NewGuid();
        var storeB = Guid.NewGuid();

        try
        {
            // Opening stock (28) the way a GRN consumer would post it —
            // there is no HTTP receipt endpoint.
            await SeedStockAsync(skuId, storeA, 28m);

            // Reason code for the cycle-count post is not needed (the post
            // uses reason "CYCLE_COUNT"), but the adjustment flow in the
            // exit check needs one — prove the endpoint works here.
            var reasonResponse = await client.PostAsJsonAsync("/api/reason-codes", new
            {
                code = "RC-ADJ-01",
                category = "ADJUSTMENT",
                description = (string?)null,
            });
            reasonResponse.StatusCode.Should().Be(HttpStatusCode.Created);

            // Reserve 5 for a POS sale.
            var reservationResponse = await client.PostAsJsonAsync("/api/reservations", new
            {
                skuId,
                storeId = storeA,
                sourceType = "POS",
                sourceId = Guid.NewGuid(),
                qty = 5m,
                expiresAt = (DateTimeOffset?)null,
            });
            reservationResponse.StatusCode.Should().Be(HttpStatusCode.Created);
            var reservation = await reservationResponse.Content.ReadFromJsonAsync<JsonElement>();
            reservation.GetProperty("status").GetString().Should().Be("ACTIVE");

            var atp = await client.GetAsync(
                $"/api/stock-balances/atp?skuId={skuId}&storeId={storeA}");
            atp.StatusCode.Should().Be(HttpStatusCode.OK);
            var atpBody = await atp.Content.ReadFromJsonAsync<JsonElement>();
            atpBody.GetProperty("availableQty").GetDecimal().Should().Be(23m);

            // Allocate 3 to store B, approve, complete.
            var allocationResponse = await client.PostAsJsonAsync("/api/allocations", new
            {
                skuId,
                fromStoreId = storeA,
                toStoreId = storeB,
                channel = (string?)null,
                qty = 3m,
                atpRuleRef = (string?)null,
            });
            allocationResponse.StatusCode.Should().Be(HttpStatusCode.Created);
            var allocation = await allocationResponse.Content.ReadFromJsonAsync<JsonElement>();
            var allocationId = allocation.GetProperty("id").GetGuid();

            var approved = await client.PostAsync($"/api/allocations/{allocationId}/approve", null);
            approved.StatusCode.Should().Be(HttpStatusCode.OK);
            var approvedBody = await approved.Content.ReadFromJsonAsync<JsonElement>();
            approvedBody.GetProperty("status").GetString().Should().Be("APPROVED");

            var completed = await client.PostAsync($"/api/allocations/{allocationId}/complete", null);
            completed.StatusCode.Should().Be(HttpStatusCode.OK);
            var completedBody = await completed.Content.ReadFromJsonAsync<JsonElement>();
            completedBody.GetProperty("status").GetString().Should().Be("COMPLETED");

            // Transfer 4 more from A to B.
            var transferred = await client.PostAsJsonAsync("/api/stock/transfer", new
            {
                fromStoreId = storeA,
                toStoreId = storeB,
                skuId,
                qty = 4m,
                batchId = (Guid?)null,
                idempotencyKey = (string?)null,
            });
            transferred.StatusCode.Should().Be(HttpStatusCode.OK);

            var balanceA = await client.GetAsync($"/api/stock-balances/{skuId}/{storeA}");
            balanceA.StatusCode.Should().Be(HttpStatusCode.OK);
            var balanceABody = await balanceA.Content.ReadFromJsonAsync<JsonElement>();
            balanceABody.GetProperty("physicalQty").GetDecimal().Should().Be(21m);
            balanceABody.GetProperty("reservedQty").GetDecimal().Should().Be(5m);
            balanceABody.GetProperty("availableQty").GetDecimal().Should().Be(16m);

            // Cycle count at A: system 21, counted 20 — posts a −1 variance.
            var countResponse = await client.PostAsJsonAsync("/api/cycle-counts", new
            {
                storeId = storeA,
                countDate = DateOnly.FromDateTime(DateTime.UtcNow),
                countedBy = (Guid?)null,
            });
            countResponse.StatusCode.Should().Be(HttpStatusCode.Created);
            var count = await countResponse.Content.ReadFromJsonAsync<JsonElement>();
            var countId = count.GetProperty("id").GetGuid();

            var started = await client.PostAsync($"/api/cycle-counts/{countId}/start", null);
            started.StatusCode.Should().Be(HttpStatusCode.OK);

            var line = await client.PostAsJsonAsync($"/api/cycle-counts/{countId}/lines", new
            {
                skuId,
                systemQty = 21m,
                countedQty = 20m,
            });
            line.StatusCode.Should().Be(HttpStatusCode.OK);

            var countCompleted = await client.PostAsync($"/api/cycle-counts/{countId}/complete", null);
            countCompleted.StatusCode.Should().Be(HttpStatusCode.OK);

            var posted = await client.PostAsync($"/api/cycle-counts/{countId}/post", null);
            posted.StatusCode.Should().Be(HttpStatusCode.OK);
            var postedBody = await posted.Content.ReadFromJsonAsync<JsonElement>();
            postedBody.GetProperty("status").GetString().Should().Be("POSTED");

            var afterCount = await client.GetAsync($"/api/stock-balances/{skuId}/{storeA}");
            var afterCountBody = await afterCount.Content.ReadFromJsonAsync<JsonElement>();
            afterCountBody.GetProperty("physicalQty").GetDecimal().Should().Be(20m);
            afterCountBody.GetProperty("availableQty").GetDecimal().Should().Be(15m);

            var ledger = await client.GetAsync(
                $"/api/ledger?skuId={skuId}&movementType=ADJUSTMENT");
            ledger.StatusCode.Should().Be(HttpStatusCode.OK);
            var ledgerBody = await ledger.Content.ReadFromJsonAsync<JsonElement>();
            ledgerBody.GetProperty("total").GetInt32().Should().Be(1);

            // Wrong-state transition: posting an already-posted count.
            var wrongState = await client.PostAsync($"/api/cycle-counts/{countId}/post", null);
            wrongState.StatusCode.Should().Be(HttpStatusCode.BadRequest);

            // Over-reservation: only 15 available now.
            var overReserved = await client.PostAsJsonAsync("/api/reservations", new
            {
                skuId,
                storeId = storeA,
                sourceType = "POS",
                sourceId = Guid.NewGuid(),
                qty = 100m,
                expiresAt = (DateTimeOffset?)null,
            });
            overReserved.StatusCode.Should().Be(HttpStatusCode.BadRequest);

            // The outbox carries the reservation, the transfer and the
            // cycle-count adjustment, each with its real aggregate id.
            using var db = _fixture.CreateDbContext();
            var outboxRows = await db.OutboxEvents
                .Where(e => e.TenantId == _fixture.TenantId)
                .ToListAsync();
            outboxRows.Should().Contain(e => e.EventType == "InventoryReservationCreated");
            outboxRows.Should().Contain(e => e.EventType == "InventoryTransferCompleted");
            outboxRows.Should().Contain(e => e.EventType == "InventoryStockAdjusted");
            outboxRows.Should().OnlyContain(e => e.Status == "PENDING");
        }
        finally
        {
            await DeleteInventoryDataAsync(_fixture.TenantId);
        }
    }

    [RequiresPostgres]
    public async Task AdjustmentFlow_DraftToPosted_Returns201s()
    {
        using var client = AuthenticatedClient();
        var skuId = Guid.NewGuid();
        var storeId = Guid.NewGuid();

        try
        {
            await SeedStockAsync(skuId, storeId, 10m);

            var reasonResponse = await client.PostAsJsonAsync("/api/reason-codes", new
            {
                code = "RC-ADJ-02",
                category = "ADJUSTMENT",
                description = (string?)null,
            });
            reasonResponse.StatusCode.Should().Be(HttpStatusCode.Created);

            var adjustmentResponse = await client.PostAsJsonAsync("/api/adjustments", new
            {
                skuId,
                storeId,
                qtyDelta = -2m,
                reasonCode = "RC-ADJ-02",
            });
            adjustmentResponse.StatusCode.Should().Be(HttpStatusCode.Created);
            var adjustment = await adjustmentResponse.Content.ReadFromJsonAsync<JsonElement>();
            var adjustmentId = adjustment.GetProperty("id").GetGuid();
            adjustment.GetProperty("status").GetString().Should().Be("DRAFT");

            var submitted = await client.PostAsync(
                $"/api/adjustments/{adjustmentId}/submit-for-approval", null);
            submitted.StatusCode.Should().Be(HttpStatusCode.OK);

            var approved = await client.PostAsync($"/api/adjustments/{adjustmentId}/approve", null);
            approved.StatusCode.Should().Be(HttpStatusCode.OK);
            var approvedBody = await approved.Content.ReadFromJsonAsync<JsonElement>();
            approvedBody.GetProperty("status").GetString().Should().Be("APPROVED");
            approvedBody.GetProperty("approvedBy").GetGuid().Should().Be(TestUserId);

            var posted = await client.PostAsync($"/api/adjustments/{adjustmentId}/post", null);
            posted.StatusCode.Should().Be(HttpStatusCode.OK);

            var balance = await client.GetAsync($"/api/stock-balances/{skuId}/{storeId}");
            var balanceBody = await balance.Content.ReadFromJsonAsync<JsonElement>();
            balanceBody.GetProperty("physicalQty").GetDecimal().Should().Be(8m);
        }
        finally
        {
            await DeleteInventoryDataAsync(_fixture.TenantId);
        }
    }

    // -- helpers ---------------------------------------------------------

    private HttpClient AuthenticatedClient()
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue(
                "Bearer", CreateAccessToken("inventory.read", "inventory.write"));
        return client;
    }

    /// <summary>
    /// Mints a platform JWT the way Identity's JwtTokenService does
    /// (HMAC-SHA256, sub + tenant_id + email + repeated perm claims),
    /// signed with the test key the factory configures the Api to
    /// validate. Inventory never mints tokens in production — this is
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

    /// <summary>
    /// Opening stock through the real posting service — the same path a
    /// GRN consumer takes. There is no HTTP receipt endpoint.
    /// </summary>
    private async Task SeedStockAsync(Guid skuId, Guid storeId, decimal qty)
    {
        using var db = _fixture.CreateDbContext();
        var posting = new StockPostingService(
            new InventoryLedgerRepository(db), new StockBalanceRepository(db));
        var row = await posting.PostInAsync(skuId, storeId, "SEED", Guid.NewGuid(), null,
            qty, null, null, null, CancellationToken.None);
        row.IsSuccess.Should().BeTrue();
        await db.SaveChangesAsync();
    }

    private static async Task DeleteInventoryDataAsync(Guid tenantId)
    {
        var connectionString = Environment.GetEnvironmentVariable("INVENTORY_TEST_CONNECTION");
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
                "cycle_count_lines",
                "inventory_ledger",
                "stock_reservations",
                "stock_allocations",
                "stock_adjustments",
                "cycle_counts",
                "stock_balances",
                "batches",
                "reason_codes",
                "outbox_events",
                "inbox_events",
            };

            foreach (var table in tables)
            {
                try
                {
                    using var command = new NpgsqlCommand(
                        $"DELETE FROM inventory.{table} WHERE tenant_id = @t", connection);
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

    private sealed class InventoryApiFactory : WebApplicationFactory<Program>
    {
        private readonly TestFixture _fixture;

        public InventoryApiFactory(TestFixture fixture)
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
                    Environment.GetEnvironmentVariable("INVENTORY_TEST_CONNECTION");
                if (!string.IsNullOrWhiteSpace(connectionString))
                {
                    overrides["ConnectionStrings:Inventory"] = connectionString;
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
                    ["ConnectionStrings:Inventory"] =
                        "Host=127.0.0.1;Port=1;Database=anaya_inventory;Username=postgres;Password=<redacted>",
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
