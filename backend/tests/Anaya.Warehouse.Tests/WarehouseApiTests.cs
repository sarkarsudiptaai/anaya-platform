// Dependency: WebApplicationFactory<Program> needs the Warehouse API's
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
using Anaya.Warehouse.Infrastructure;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.IdentityModel.Tokens;
using Npgsql;
using Xunit;

namespace Anaya.Warehouse.Tests;

/// <summary>
/// End-to-end HTTP tests for the Warehouse API, running the real
/// application in memory against a real PostgreSQL database. Auth is
/// ENFORCED (blueprint §8: JWT bearer + a fallback policy requiring an
/// authenticated user on every controller; [AllowAnonymous] only on
/// /health and /health/ready). Tests mint their own platform JWTs with
/// the test signing key — the same key/issuer/audience the Api
/// validates — so no Identity service or Keycloak is needed: Warehouse
/// only validates Identity's tokens, it never logs anyone in.
///
/// The API is pointed at the test database and the fixture tenant by
/// overriding the app's configuration in memory:
///   ConnectionStrings:Warehouse = WAREHOUSE_TEST_CONNECTION (only when set)
///   Tenancy:DefaultTenantId     = fixture TenantId
///   Jwt:SigningKey/Issuer/Audience/AccessTokenMinutes/RefreshTokenDays
///     = fixed test values (a signing key of 32+ chars, so startup's
///     fail-fast key check passes without depending on appsettings files).
/// Tokens carry a tenant_id claim equal to the fixture tenant id, so the
/// HttpContextTenantProvider stamps every row with it and the fixture
/// cleanup (plus DeleteWarehouseDataAsync below) can remove them. The
/// token's sub claim is a fixed Guid.
///
/// There is no HTTP stock endpoint — Warehouse owns locations and the
/// physical work, not quantities — so the full-flow test drives the whole
/// lifecycle over HTTP: warehouse → location → putaway → pick → transfer
/// (dispatch → short receipt), checking the outbox rows at the end.
///
/// VERIFIED endpoint surface (read from Anaya.Warehouse.Api on
/// 2026-12-04 — controllers declare their own explicit routes):
///   GET  /api/warehouses, /api/storage-locations, /api/putaways,
///        /api/picks, /api/stock-transfers → 200, body { items, page,
///        pageSize, total } (warehouse.read)
///   GET  /api/warehouses/{id}, /api/storage-locations/{id},
///        /api/putaways/{id}, /api/picks/{id}, /api/stock-transfers/{id}
///        → 200 (warehouse.read)
///   GET  /api/putaways/{id}/lines, /api/picks/{id}/lines,
///        /api/stock-transfers/{id}/lines → 200 (warehouse.read)
///   POST /api/warehouses, /api/storage-locations, /api/putaways,
///        /api/picks, /api/stock-transfers → 201, body is the response
///        DTO (warehouse.write)
///   POST /api/putaways/{id}/lines, /api/picks/{id}/lines,
///        /api/stock-transfers/{id}/lines → 200, body is the line
///        response (warehouse.write)
///   DELETE /api/putaways/{id}/lines/{lineId}, /api/picks/{id}/lines/{lineId},
///        /api/stock-transfers/{id}/lines/{lineId} → 204
///        (warehouse.write)
///   POST /api/putaways/{id}/start, /complete → 200 (warehouse.write)
///   POST /api/picks/{id}/start, /complete, /cancel → 200
///        (warehouse.write)
///   POST /api/stock-transfers/{id}/dispatch, /receive, /cancel → 200
///        (warehouse.write)
///   PUT  /api/warehouses/{id}, /api/storage-locations/{id} → 200
///        (warehouse.write)
///   DELETE /api/warehouses/{id}, /api/storage-locations/{id} → 204
///        (warehouse.write)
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
public sealed class WarehouseApiTests : IClassFixture<TestFixture>, IDisposable
{
    private const string TestSigningKey = "test-signing-key-that-is-long-enough-0123456789";
    private const string TestIssuer = "anaya-test";
    private const string TestAudience = "anaya-test";

    // Fixed acting user: the token sub claim is the acting user's id.
    private static readonly Guid TestUserId = Guid.Parse("11111111-1111-1111-1111-111111111111");

    private readonly TestFixture _fixture;
    private readonly WarehouseApiFactory _factory;

    public WarehouseApiTests(TestFixture fixture)
    {
        _fixture = fixture;
        _factory = new WarehouseApiFactory(fixture);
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
    public async Task Anonymous_ListWarehouses_Returns401()
    {
        using var client = _factory.CreateClient();

        var response = await client.GetAsync("/api/warehouses");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Anonymous_ListStockTransfers_Returns401()
    {
        using var client = _factory.CreateClient();

        var response = await client.GetAsync("/api/stock-transfers");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task ReadOnlyToken_CreateWarehouse_Returns403()
    {
        using var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", CreateAccessToken("warehouse.read"));

        var response = await client.PostAsJsonAsync("/api/warehouses", new
        {
            code = "WH-001",
            name = "Main",
            storeId = (Guid?)null,
            address = (string?)null,
        });

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task CreateWarehouse_InvalidBody_Returns400()
    {
        using var client = AuthenticatedClient();

        // Code must not be empty — validation fails before any handler
        // touches the database.
        var response = await client.PostAsJsonAsync("/api/warehouses", new
        {
            code = "",
            name = "Main",
            storeId = (Guid?)null,
            address = (string?)null,
        });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [RequiresPostgres]
    public async Task GetWarehouse_UnknownId_Returns404()
    {
        using var client = AuthenticatedClient();

        try
        {
            var response = await client.GetAsync($"/api/warehouses/{Guid.NewGuid()}");

            response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        }
        finally
        {
            await DeleteWarehouseDataAsync(_fixture.TenantId);
        }
    }

    [RequiresPostgres]
    public async Task FullFlow_PutawayPickTransfer_Returns201s_AndWrongState_Returns400()
    {
        using var client = AuthenticatedClient();
        var storeA = Guid.NewGuid();
        var storeB = Guid.NewGuid();

        try
        {
            // Warehouse + location.
            var warehouseResponse = await client.PostAsJsonAsync("/api/warehouses", new
            {
                code = "WH-" + Guid.NewGuid().ToString("N")[..8],
                name = "Main Warehouse",
                storeId = (Guid?)null,
                address = (string?)null,
            });
            warehouseResponse.StatusCode.Should().Be(HttpStatusCode.Created);
            var warehouse = await warehouseResponse.Content.ReadFromJsonAsync<JsonElement>();
            var warehouseId = warehouse.GetProperty("id").GetGuid();

            var locationResponse = await client.PostAsJsonAsync("/api/storage-locations", new
            {
                warehouseId,
                code = "A-01",
                zone = "Zone A",
                capacity = 100m,
            });
            locationResponse.StatusCode.Should().Be(HttpStatusCode.Created);
            var location = await locationResponse.Content.ReadFromJsonAsync<JsonElement>();
            var locationId = location.GetProperty("id").GetGuid();

            // Putaway: create → line → start → complete.
            var putawayResponse = await client.PostAsJsonAsync("/api/putaways", new
            {
                grnId = Guid.NewGuid(),
                warehouseId,
                putawayDate = DateOnly.FromDateTime(DateTime.UtcNow),
            });
            putawayResponse.StatusCode.Should().Be(HttpStatusCode.Created);
            var putaway = await putawayResponse.Content.ReadFromJsonAsync<JsonElement>();
            var putawayId = putaway.GetProperty("id").GetGuid();
            putaway.GetProperty("status").GetString().Should().Be("DRAFT");

            var putawayLine = await client.PostAsJsonAsync($"/api/putaways/{putawayId}/lines", new
            {
                skuId = Guid.NewGuid(),
                locationId,
                qty = 5m,
            });
            putawayLine.StatusCode.Should().Be(HttpStatusCode.OK);

            var putawayStarted = await client.PostAsync($"/api/putaways/{putawayId}/start", null);
            putawayStarted.StatusCode.Should().Be(HttpStatusCode.OK);

            var putawayCompleted = await client.PostAsync($"/api/putaways/{putawayId}/complete", null);
            putawayCompleted.StatusCode.Should().Be(HttpStatusCode.OK);
            var putawayBody = await putawayCompleted.Content.ReadFromJsonAsync<JsonElement>();
            putawayBody.GetProperty("status").GetString().Should().Be("COMPLETED");

            // Wrong-state: completing a COMPLETED putaway.
            var putawayAgain = await client.PostAsync($"/api/putaways/{putawayId}/complete", null);
            putawayAgain.StatusCode.Should().Be(HttpStatusCode.BadRequest);

            // Pick: create → line → start → complete.
            var pickResponse = await client.PostAsJsonAsync("/api/picks", new
            {
                orderId = Guid.NewGuid(),
                warehouseId,
                picker = (Guid?)null,
            });
            pickResponse.StatusCode.Should().Be(HttpStatusCode.Created);
            var pick = await pickResponse.Content.ReadFromJsonAsync<JsonElement>();
            var pickId = pick.GetProperty("id").GetGuid();

            var pickLine = await client.PostAsJsonAsync($"/api/picks/{pickId}/lines", new
            {
                skuId = Guid.NewGuid(),
                locationId,
                qtyPicked = 2m,
            });
            pickLine.StatusCode.Should().Be(HttpStatusCode.OK);

            var pickStarted = await client.PostAsync($"/api/picks/{pickId}/start", null);
            pickStarted.StatusCode.Should().Be(HttpStatusCode.OK);

            var pickCompleted = await client.PostAsync($"/api/picks/{pickId}/complete", null);
            pickCompleted.StatusCode.Should().Be(HttpStatusCode.OK);
            var pickBody = await pickCompleted.Content.ReadFromJsonAsync<JsonElement>();
            pickBody.GetProperty("status").GetString().Should().Be("COMPLETED");

            // Transfer: create → line → dispatch → short receipt (4 of 5).
            var transferResponse = await client.PostAsJsonAsync("/api/stock-transfers", new
            {
                transferNumber = "TRF-" + Guid.NewGuid().ToString("N")[..8],
                fromStoreId = storeA,
                toStoreId = storeB,
                idempotencyKey = (string?)null,
            });
            transferResponse.StatusCode.Should().Be(HttpStatusCode.Created);
            var transfer = await transferResponse.Content.ReadFromJsonAsync<JsonElement>();
            var transferId = transfer.GetProperty("id").GetGuid();

            var transferLine = await client.PostAsJsonAsync($"/api/stock-transfers/{transferId}/lines", new
            {
                skuId = Guid.NewGuid(),
                qty = 5m,
            });
            transferLine.StatusCode.Should().Be(HttpStatusCode.OK);
            var transferLineBody = await transferLine.Content.ReadFromJsonAsync<JsonElement>();
            var transferLineId = transferLineBody.GetProperty("id").GetGuid();

            var dispatched = await client.PostAsync($"/api/stock-transfers/{transferId}/dispatch", null);
            dispatched.StatusCode.Should().Be(HttpStatusCode.OK);
            var dispatchedBody = await dispatched.Content.ReadFromJsonAsync<JsonElement>();
            dispatchedBody.GetProperty("status").GetString().Should().Be("IN_TRANSIT");

            var received = await client.PostAsJsonAsync($"/api/stock-transfers/{transferId}/receive", new
            {
                lines = new[]
                {
                    new { transferLineId, qtyReceived = 4m },
                },
            });
            received.StatusCode.Should().Be(HttpStatusCode.OK);
            var receivedBody = await received.Content.ReadFromJsonAsync<JsonElement>();
            receivedBody.GetProperty("status").GetString().Should().Be("RECEIVED");

            var lines = await client.GetAsync($"/api/stock-transfers/{transferId}/lines");
            var linesBody = await lines.Content.ReadFromJsonAsync<JsonElement>();
            linesBody.GetProperty("total").GetInt32().Should().Be(1);
            linesBody.GetProperty("items")[0].GetProperty("qtyReceived").GetDecimal().Should().Be(4m);

            // Wrong-state: receiving a DRAFT transfer.
            var draftTransfer = await client.PostAsJsonAsync("/api/stock-transfers", new
            {
                transferNumber = "TRF-" + Guid.NewGuid().ToString("N")[..8],
                fromStoreId = storeA,
                toStoreId = storeB,
                idempotencyKey = (string?)null,
            });
            var draft = await draftTransfer.Content.ReadFromJsonAsync<JsonElement>();
            var draftId = draft.GetProperty("id").GetGuid();
            var draftLine = await client.PostAsJsonAsync($"/api/stock-transfers/{draftId}/lines", new
            {
                skuId = Guid.NewGuid(),
                qty = 5m,
            });
            var draftLineBody = await draftLine.Content.ReadFromJsonAsync<JsonElement>();
            var draftLineId = draftLineBody.GetProperty("id").GetGuid();

            var receiveDraft = await client.PostAsJsonAsync($"/api/stock-transfers/{draftId}/receive", new
            {
                lines = new[]
                {
                    new { transferLineId = draftLineId, qtyReceived = 5m },
                },
            });
            receiveDraft.StatusCode.Should().Be(HttpStatusCode.BadRequest);

            // Over-receipt: 6 of 5.
            var dispatchedDraft = await client.PostAsync($"/api/stock-transfers/{draftId}/dispatch", null);
            dispatchedDraft.StatusCode.Should().Be(HttpStatusCode.OK);
            var overReceived = await client.PostAsJsonAsync($"/api/stock-transfers/{draftId}/receive", new
            {
                lines = new[]
                {
                    new { transferLineId = draftLineId, qtyReceived = 6m },
                },
            });
            overReceived.StatusCode.Should().Be(HttpStatusCode.BadRequest);

            // The outbox carries one row per completed piece of work, each
            // with its real aggregate id.
            using var db = _fixture.CreateDbContext();
            var outboxRows = await db.OutboxEvents
                .Where(e => e.TenantId == _fixture.TenantId)
                .ToListAsync();
            outboxRows.Should().Contain(e => e.EventType == "WarehouseCreated");
            outboxRows.Should().Contain(e => e.EventType == "WarehousePutawayCompleted");
            outboxRows.Should().Contain(e => e.EventType == "WarehousePickCompleted");
            outboxRows.Should().Contain(e => e.EventType == "WarehouseStockTransferDispatched");
            outboxRows.Should().Contain(e => e.EventType == "WarehouseStockTransferReceived");
            outboxRows.Should().OnlyContain(e => e.Status == "PENDING");
        }
        finally
        {
            await DeleteWarehouseDataAsync(_fixture.TenantId);
        }
    }

    [RequiresPostgres]
    public async Task DeleteGuards_Returns409_And_EmptyDelete_Returns204()
    {
        using var client = AuthenticatedClient();

        try
        {
            var warehouseResponse = await client.PostAsJsonAsync("/api/warehouses", new
            {
                code = "WH-" + Guid.NewGuid().ToString("N")[..8],
                name = "Guarded",
                storeId = (Guid?)null,
                address = (string?)null,
            });
            var warehouse = await warehouseResponse.Content.ReadFromJsonAsync<JsonElement>();
            var warehouseId = warehouse.GetProperty("id").GetGuid();

            var locationResponse = await client.PostAsJsonAsync("/api/storage-locations", new
            {
                warehouseId,
                code = "A-01",
                zone = (string?)null,
                capacity = (decimal?)null,
            });
            var location = await locationResponse.Content.ReadFromJsonAsync<JsonElement>();
            var locationId = location.GetProperty("id").GetGuid();

            var putawayResponse = await client.PostAsJsonAsync("/api/putaways", new
            {
                grnId = Guid.NewGuid(),
                warehouseId,
                putawayDate = (DateOnly?)null,
            });
            var putaway = await putawayResponse.Content.ReadFromJsonAsync<JsonElement>();
            var putawayId = putaway.GetProperty("id").GetGuid();
            await client.PostAsJsonAsync($"/api/putaways/{putawayId}/lines", new
            {
                skuId = Guid.NewGuid(),
                locationId,
                qty = 1m,
            });

            // The location is referenced by a putaway line: 409.
            var deleteLocation = await client.DeleteAsync($"/api/storage-locations/{locationId}");
            deleteLocation.StatusCode.Should().Be(HttpStatusCode.Conflict);

            // The warehouse is referenced by the location and the putaway: 409.
            var deleteWarehouse = await client.DeleteAsync($"/api/warehouses/{warehouseId}");
            deleteWarehouse.StatusCode.Should().Be(HttpStatusCode.Conflict);

            // An empty warehouse deletes cleanly: 204.
            var emptyResponse = await client.PostAsJsonAsync("/api/warehouses", new
            {
                code = "WH-" + Guid.NewGuid().ToString("N")[..8],
                name = "Empty",
                storeId = (Guid?)null,
                address = (string?)null,
            });
            var empty = await emptyResponse.Content.ReadFromJsonAsync<JsonElement>();
            var emptyId = empty.GetProperty("id").GetGuid();
            var deleteEmpty = await client.DeleteAsync($"/api/warehouses/{emptyId}");
            deleteEmpty.StatusCode.Should().Be(HttpStatusCode.NoContent);

            // Unknown ids: 404.
            var deleteUnknown = await client.DeleteAsync($"/api/warehouses/{Guid.NewGuid()}");
            deleteUnknown.StatusCode.Should().Be(HttpStatusCode.NotFound);
        }
        finally
        {
            await DeleteWarehouseDataAsync(_fixture.TenantId);
        }
    }

    // -- helpers ---------------------------------------------------------

    private HttpClient AuthenticatedClient()
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue(
                "Bearer", CreateAccessToken("warehouse.read", "warehouse.write"));
        return client;
    }

    /// <summary>
    /// Mints a platform JWT the way Identity's JwtTokenService does
    /// (HMAC-SHA256, sub + tenant_id + email + repeated perm claims),
    /// signed with the test key the factory configures the Api to
    /// validate. Warehouse never mints tokens in production — this is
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

    private static async Task DeleteWarehouseDataAsync(Guid tenantId)
    {
        var connectionString = Environment.GetEnvironmentVariable("WAREHOUSE_TEST_CONNECTION");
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
                "putaway_lines",
                "pick_lines",
                "stock_transfer_lines",
                "putaways",
                "picks",
                "storage_locations",
                "stock_transfers",
                "warehouses",
                "outbox_events",
                "inbox_events",
            };

            foreach (var table in tables)
            {
                try
                {
                    using var command = new NpgsqlCommand(
                        $"DELETE FROM warehouse.{table} WHERE tenant_id = @t", connection);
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

    private sealed class WarehouseApiFactory : WebApplicationFactory<Program>
    {
        private readonly TestFixture _fixture;

        public WarehouseApiFactory(TestFixture fixture)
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
                    Environment.GetEnvironmentVariable("WAREHOUSE_TEST_CONNECTION");
                if (!string.IsNullOrWhiteSpace(connectionString))
                {
                    overrides["ConnectionStrings:Warehouse"] = connectionString;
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
                    ["ConnectionStrings:Warehouse"] =
                        "Host=127.0.0.1;Port=1;Database=anaya_warehouse;Username=postgres;Password=<redacted>",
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
