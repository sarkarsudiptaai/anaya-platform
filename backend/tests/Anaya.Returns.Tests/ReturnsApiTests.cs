// Dependency: WebApplicationFactory<Program> needs the Returns API's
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
using Anaya.Returns.Infrastructure;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.IdentityModel.Tokens;
using Npgsql;
using Xunit;

namespace Anaya.Returns.Tests;

/// <summary>
/// End-to-end HTTP tests for the Returns API, running the real application
/// in memory against a real PostgreSQL database. Auth is ENFORCED
/// (blueprint §8: JWT bearer + a fallback policy requiring an
/// authenticated user on every controller; [AllowAnonymous] only on
/// /health and /health/ready). Tests mint their own platform JWTs with
/// the test signing key — the same key/issuer/audience the Api
/// validates — so no Identity service or Keycloak is needed: Returns only
/// validates Identity's tokens, it never logs anyone in.
///
/// The API is pointed at the test database and the fixture tenant by
/// overriding the app's configuration in memory:
///   ConnectionStrings:Returns   = RETURNS_TEST_CONNECTION (only when set)
///   Tenancy:DefaultTenantId     = fixture TenantId
///   Jwt:SigningKey/Issuer/Audience/AccessTokenMinutes/RefreshTokenDays
///     = fixed test values (a signing key of 32+ chars, so startup's
///     fail-fast key check passes without depending on appsettings files).
/// Tokens carry a tenant_id claim equal to the fixture tenant id, so the
/// HttpContextTenantProvider stamps every row with it and the fixture
/// cleanup (plus DeleteReturnsDataAsync below) can remove them. The
/// token's sub claim is a fixed Guid.
///
/// The full-flow test drives the whole return lifecycle over HTTP:
/// create → start-inspection → inspect → update line → mark-restocked →
/// close, checking the outbox rows at the end. Separate tests drive the
/// refund flow (create → approve → process → REFUNDED), the exchange flow
/// and the disposal flow.
///
/// VERIFIED endpoint surface (read from Anaya.Returns.Api on 2026-12-04 —
/// controllers declare their own explicit routes):
///   GET  /api/returns → 200, body { items, page, pageSize, total }
///        (returns.read)
///   GET  /api/returns/{id} → 200 (returns.read)
///   GET  /api/returns/{id}/lines → 200 (returns.read)
///   GET  /api/returns/{returnId}/inspections, /refunds, /exchanges → 200
///        (returns.read)
///   GET  /api/returns/{returnId}/inspections/{id}, /refunds/{id},
///        /exchanges/{id} → 200 (returns.read)
///   POST /api/returns → 201, body is the response DTO (returns.write)
///   POST /api/returns/{id}/lines → 200 (returns.write)
///   PUT  /api/returns/{id}/lines/{lineId} → 200 (returns.write)
///   DELETE /api/returns/{id}/lines/{lineId} → 204 (returns.write)
///   POST /api/returns/{id}/start-inspection, /mark-restocked,
///        /mark-disposed, /close → 200 (returns.write)
///   POST /api/returns/{returnId}/inspections → 201 (returns.write)
///   POST /api/returns/{returnId}/refunds → 201 (returns.write)
///   POST /api/returns/{returnId}/refunds/{id}/approve, /process, /fail
///        → 200 (returns.write)
///   POST /api/returns/{returnId}/exchanges → 201 (returns.write)
///   Status mapping: validation → 400, not_found → 404, conflict → 409,
///   missing/invalid token → 401, authenticated but lacking the
///   permission → 403.
///   Request bodies are the *Request records, camelCase JSON, exactly as
///   the exit-check Swagger flow sends them. Return numbers and
///   idempotency keys are unique per the DDL, so every test uses a Guid
///   suffix.
/// Tests that touch data need PostgreSQL — see
/// <see cref="RequiresPostgresAttribute"/> and tests/README.md. The health
/// and anonymous/forbidden tests need no database: auth runs before any
/// handler touches it.
/// </summary>
public sealed class ReturnsApiTests : IClassFixture<TestFixture>, IDisposable
{
    private const string TestSigningKey = "test-signing-key-that-is-long-enough-0123456789";
    private const string TestIssuer = "anaya-test";
    private const string TestAudience = "anaya-test";

    // Fixed acting user: the token sub claim is the acting user's id.
    private static readonly Guid TestUserId = Guid.Parse("11111111-1111-1111-1111-111111111111");

    private readonly TestFixture _fixture;
    private readonly ReturnsApiFactory _factory;

    public ReturnsApiTests(TestFixture fixture)
    {
        _fixture = fixture;
        _factory = new ReturnsApiFactory(fixture);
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
    public async Task Anonymous_ListReturns_Returns401()
    {
        using var client = _factory.CreateClient();

        var response = await client.GetAsync("/api/returns");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Anonymous_ListInspections_Returns401()
    {
        using var client = _factory.CreateClient();

        var response = await client.GetAsync($"/api/returns/{Guid.NewGuid()}/inspections");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task ReadOnlyToken_CreateReturn_Returns403()
    {
        using var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", CreateAccessToken("returns.read"));

        var response = await client.PostAsJsonAsync("/api/returns", new
        {
            returnNumber = "RET-1",
            sourceType = "POS_SALE",
            sourceId = Guid.NewGuid(),
            storeId = Guid.NewGuid(),
            customerId = (Guid?)null,
            reasonCode = "DAMAGED",
            returnDate = "2026-12-04",
            idempotencyKey = "key-1",
            lines = new[]
            {
                new { skuId = Guid.NewGuid(), qtyReturned = 1m, condition = "GOOD" },
            },
        });

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task CreateReturn_InvalidBody_Returns400()
    {
        using var client = AuthenticatedClient();

        // An empty return number fails validation before any handler
        // touches the database.
        var response = await client.PostAsJsonAsync("/api/returns", new
        {
            returnNumber = "",
            sourceType = "POS_SALE",
            sourceId = Guid.NewGuid(),
            storeId = Guid.NewGuid(),
            customerId = (Guid?)null,
            reasonCode = "DAMAGED",
            returnDate = "2026-12-04",
            idempotencyKey = "key-1",
            lines = new[]
            {
                new { skuId = Guid.NewGuid(), qtyReturned = 1m, condition = "GOOD" },
            },
        });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [RequiresPostgres]
    public async Task GetReturn_UnknownId_Returns404()
    {
        using var client = AuthenticatedClient();

        try
        {
            var response = await client.GetAsync($"/api/returns/{Guid.NewGuid()}");

            response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        }
        finally
        {
            await DeleteReturnsDataAsync(_fixture.TenantId);
        }
    }

    [RequiresPostgres]
    public async Task GetInspection_UnknownId_Returns404()
    {
        using var client = AuthenticatedClient();

        try
        {
            var response = await client.GetAsync(
                $"/api/returns/{Guid.NewGuid()}/inspections/{Guid.NewGuid()}");

            response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        }
        finally
        {
            await DeleteReturnsDataAsync(_fixture.TenantId);
        }
    }

    [RequiresPostgres]
    public async Task ListEndpoints_Return200_WithPagedShape()
    {
        using var client = AuthenticatedClient();
        var suffix = Guid.NewGuid().ToString("N")[..8];

        try
        {
            var created = await client.PostAsJsonAsync("/api/returns", new
            {
                returnNumber = "RET-" + suffix,
                sourceType = "POS_SALE",
                sourceId = Guid.NewGuid(),
                storeId = Guid.NewGuid(),
                customerId = (Guid?)null,
                reasonCode = "DAMAGED",
                returnDate = "2026-12-04",
                idempotencyKey = "key-" + suffix,
                lines = new[]
                {
                    new { skuId = Guid.NewGuid(), qtyReturned = 1m, condition = "GOOD" },
                },
            });
            created.StatusCode.Should().Be(HttpStatusCode.Created);
            var body = await created.Content.ReadFromJsonAsync<JsonElement>();
            var returnId = body.GetProperty("id").GetGuid();

            foreach (var path in new[]
            {
                "/api/returns",
                $"/api/returns/{returnId}/lines",
                $"/api/returns/{returnId}/inspections",
                $"/api/returns/{returnId}/refunds",
                $"/api/returns/{returnId}/exchanges",
            })
            {
                var response = await client.GetAsync(path);
                response.StatusCode.Should().Be(HttpStatusCode.OK);
                var listBody = await response.Content.ReadFromJsonAsync<JsonElement>();
                listBody.GetProperty("items").ValueKind.Should().Be(JsonValueKind.Array);
                listBody.GetProperty("total").GetInt32().Should().BeGreaterThanOrEqualTo(0);
            }
        }
        finally
        {
            await DeleteReturnsDataAsync(_fixture.TenantId);
        }
    }

    [RequiresPostgres]
    public async Task FullFlow_CreateInspectRestockClose_OverHttp()
    {
        using var client = AuthenticatedClient();
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var sourceId = Guid.NewGuid();
        var skuId = Guid.NewGuid();

        try
        {
            var created = await client.PostAsJsonAsync("/api/returns", new
            {
                returnNumber = "RET-" + suffix,
                sourceType = "POS_SALE",
                sourceId,
                storeId = Guid.NewGuid(),
                customerId = (Guid?)null,
                reasonCode = "DAMAGED",
                returnDate = "2026-12-04",
                idempotencyKey = "key-" + suffix,
                lines = new[]
                {
                    new { skuId, qtyReturned = 2m, condition = "GOOD" },
                },
            });
            created.StatusCode.Should().Be(HttpStatusCode.Created);
            var createdBody = await created.Content.ReadFromJsonAsync<JsonElement>();
            var returnId = createdBody.GetProperty("id").GetGuid();
            createdBody.GetProperty("status").GetString().Should().Be("RECEIVED");

            var started = await client.PostAsync($"/api/returns/{returnId}/start-inspection", null);
            started.StatusCode.Should().Be(HttpStatusCode.OK);
            var startedBody = await started.Content.ReadFromJsonAsync<JsonElement>();
            startedBody.GetProperty("status").GetString().Should().Be("UNDER_INSPECTION");

            var inspected = await client.PostAsJsonAsync($"/api/returns/{returnId}/inspections", new
            {
                inspector = TestUserId,
                result = "RESTOCK",
                remarks = "Saleable",
            });
            inspected.StatusCode.Should().Be(HttpStatusCode.Created);
            var inspectedBody = await inspected.Content.ReadFromJsonAsync<JsonElement>();
            inspectedBody.GetProperty("result").GetString().Should().Be("RESTOCK");

            var lines = await client.GetAsync($"/api/returns/{returnId}/lines");
            var linesBody = await lines.Content.ReadFromJsonAsync<JsonElement>();
            linesBody.GetProperty("total").GetInt32().Should().Be(1);
            var lineId = linesBody.GetProperty("items")[0].GetProperty("id").GetGuid();

            var updated = await client.PutAsJsonAsync($"/api/returns/{returnId}/lines/{lineId}", new
            {
                condition = "DAMAGED",
                qtyRestocked = 1m,
                qtyDisposed = 1m,
            });
            updated.StatusCode.Should().Be(HttpStatusCode.OK);
            var updatedBody = await updated.Content.ReadFromJsonAsync<JsonElement>();
            updatedBody.GetProperty("qtyRestocked").GetDecimal().Should().Be(1m);
            updatedBody.GetProperty("qtyDisposed").GetDecimal().Should().Be(1m);

            var restocked = await client.PostAsync($"/api/returns/{returnId}/mark-restocked", null);
            restocked.StatusCode.Should().Be(HttpStatusCode.OK);
            var restockedBody = await restocked.Content.ReadFromJsonAsync<JsonElement>();
            restockedBody.GetProperty("status").GetString().Should().Be("RESTOCKED");

            var closed = await client.PostAsync($"/api/returns/{returnId}/close", null);
            closed.StatusCode.Should().Be(HttpStatusCode.OK);
            var closedBody = await closed.Content.ReadFromJsonAsync<JsonElement>();
            closedBody.GetProperty("status").GetString().Should().Be("CLOSED");

            var closeAgain = await client.PostAsync($"/api/returns/{returnId}/close", null);
            closeAgain.StatusCode.Should().Be(HttpStatusCode.BadRequest);

            using var db = _fixture.CreateDbContext();
            var outboxRows = await db.OutboxEvents
                .Where(e => e.TenantId == _fixture.TenantId)
                .ToListAsync();
            outboxRows.Should().Contain(e => e.EventType == "ReturnReceived");
            outboxRows.Should().Contain(e => e.EventType == "ReturnInspected");
            outboxRows.Should().Contain(e => e.EventType == "ReturnRestocked");
            outboxRows.Should().OnlyContain(e => e.Status == "PENDING");
        }
        finally
        {
            await DeleteReturnsDataAsync(_fixture.TenantId);
        }
    }

    [RequiresPostgres]
    public async Task RefundFlow_CreateApproveProcess_OverHttp()
    {
        using var client = AuthenticatedClient();
        var suffix = Guid.NewGuid().ToString("N")[..8];

        try
        {
            var returnId = await CreateReturnAsync(client, suffix);

            var started = await client.PostAsync($"/api/returns/{returnId}/start-inspection", null);
            started.StatusCode.Should().Be(HttpStatusCode.OK);

            var inspected = await client.PostAsJsonAsync($"/api/returns/{returnId}/inspections", new
            {
                inspector = TestUserId,
                result = "RESTOCK",
                remarks = (string?)null,
            });
            inspected.StatusCode.Should().Be(HttpStatusCode.Created);
            await AccountSingleLineAsync(client, returnId);

            // A refund before approval cannot be processed: 400.
            var refunded = await client.PostAsJsonAsync($"/api/returns/{returnId}/refunds", new
            {
                amount = 100m,
                method = "UPI",
            });
            refunded.StatusCode.Should().Be(HttpStatusCode.Created);
            var refundBody = await refunded.Content.ReadFromJsonAsync<JsonElement>();
            var refundId = refundBody.GetProperty("id").GetGuid();
            refundBody.GetProperty("status").GetString().Should().Be("PENDING");

            var processEarly = await client.PostAsync(
                $"/api/returns/{returnId}/refunds/{refundId}/process", null);
            processEarly.StatusCode.Should().Be(HttpStatusCode.BadRequest);

            var approved = await client.PostAsync(
                $"/api/returns/{returnId}/refunds/{refundId}/approve", null);
            approved.StatusCode.Should().Be(HttpStatusCode.OK);
            var approvedBody = await approved.Content.ReadFromJsonAsync<JsonElement>();
            approvedBody.GetProperty("status").GetString().Should().Be("APPROVED");

            var processed = await client.PostAsync(
                $"/api/returns/{returnId}/refunds/{refundId}/process", null);
            processed.StatusCode.Should().Be(HttpStatusCode.OK);
            var processedBody = await processed.Content.ReadFromJsonAsync<JsonElement>();
            processedBody.GetProperty("status").GetString().Should().Be("PROCESSED");
            processedBody.GetProperty("processedAt").ValueKind.Should().NotBe(JsonValueKind.Null);

            var ret = await client.GetAsync($"/api/returns/{returnId}");
            var retBody = await ret.Content.ReadFromJsonAsync<JsonElement>();
            retBody.GetProperty("status").GetString().Should().Be("REFUNDED");

            using var db = _fixture.CreateDbContext();
            var outboxRows = await db.OutboxEvents
                .Where(e => e.TenantId == _fixture.TenantId)
                .ToListAsync();
            outboxRows.Should().Contain(e => e.EventType == "ReturnRefunded");
        }
        finally
        {
            await DeleteReturnsDataAsync(_fixture.TenantId);
        }
    }

    [RequiresPostgres]
    public async Task ExchangeFlow_CreateExchange_OverHttp()
    {
        using var client = AuthenticatedClient();
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var newSkuId = Guid.NewGuid();

        try
        {
            var returnId = await CreateReturnAsync(client, suffix);

            await client.PostAsync($"/api/returns/{returnId}/start-inspection", null);
            await client.PostAsJsonAsync($"/api/returns/{returnId}/inspections", new
            {
                inspector = TestUserId,
                result = "RESTOCK",
                remarks = (string?)null,
            });
            await AccountSingleLineAsync(client, returnId);

            var exchanged = await client.PostAsJsonAsync($"/api/returns/{returnId}/exchanges", new
            {
                newSkuId,
                qty = 1m,
                priceDifference = 50m,
            });
            exchanged.StatusCode.Should().Be(HttpStatusCode.Created);
            var exchangedBody = await exchanged.Content.ReadFromJsonAsync<JsonElement>();
            exchangedBody.GetProperty("newSkuId").GetGuid().Should().Be(newSkuId);
            exchangedBody.GetProperty("priceDifference").GetDecimal().Should().Be(50m);

            var ret = await client.GetAsync($"/api/returns/{returnId}");
            var retBody = await ret.Content.ReadFromJsonAsync<JsonElement>();
            retBody.GetProperty("status").GetString().Should().Be("EXCHANGED");

            using var db = _fixture.CreateDbContext();
            var outboxRows = await db.OutboxEvents
                .Where(e => e.TenantId == _fixture.TenantId)
                .ToListAsync();
            outboxRows.Should().Contain(e => e.EventType == "ReturnExchanged");
        }
        finally
        {
            await DeleteReturnsDataAsync(_fixture.TenantId);
        }
    }

    [RequiresPostgres]
    public async Task DisposeFlow_MarkDisposed_OverHttp()
    {
        using var client = AuthenticatedClient();
        var suffix = Guid.NewGuid().ToString("N")[..8];

        try
        {
            var returnId = await CreateReturnAsync(client, suffix, qtyReturned: 2m);

            await client.PostAsync($"/api/returns/{returnId}/start-inspection", null);
            await client.PostAsJsonAsync($"/api/returns/{returnId}/inspections", new
            {
                inspector = TestUserId,
                result = "DISPOSE",
                remarks = "Damaged beyond repair",
            });

            var lines = await client.GetAsync($"/api/returns/{returnId}/lines");
            var linesBody = await lines.Content.ReadFromJsonAsync<JsonElement>();
            var lineId = linesBody.GetProperty("items")[0].GetProperty("id").GetGuid();

            var updated = await client.PutAsJsonAsync($"/api/returns/{returnId}/lines/{lineId}", new
            {
                condition = "DAMAGED",
                qtyRestocked = 0m,
                qtyDisposed = 2m,
            });
            updated.StatusCode.Should().Be(HttpStatusCode.OK);

            var disposed = await client.PostAsync($"/api/returns/{returnId}/mark-disposed", null);
            disposed.StatusCode.Should().Be(HttpStatusCode.OK);
            var disposedBody = await disposed.Content.ReadFromJsonAsync<JsonElement>();
            disposedBody.GetProperty("status").GetString().Should().Be("DISPOSED");

            using var db = _fixture.CreateDbContext();
            var outboxRows = await db.OutboxEvents
                .Where(e => e.TenantId == _fixture.TenantId)
                .ToListAsync();
            outboxRows.Should().Contain(e => e.EventType == "ReturnDisposed");
        }
        finally
        {
            await DeleteReturnsDataAsync(_fixture.TenantId);
        }
    }

    [RequiresPostgres]
    public async Task CreateReturn_IdempotencyReplay_And_DuplicateNumber_OverHttp()
    {
        using var client = AuthenticatedClient();
        var suffix = Guid.NewGuid().ToString("N")[..8];

        try
        {
            var first = await client.PostAsJsonAsync("/api/returns", new
            {
                returnNumber = "RET-" + suffix,
                sourceType = "POS_SALE",
                sourceId = Guid.NewGuid(),
                storeId = Guid.NewGuid(),
                customerId = (Guid?)null,
                reasonCode = "DAMAGED",
                returnDate = "2026-12-04",
                idempotencyKey = "key-" + suffix,
                lines = new[]
                {
                    new { skuId = Guid.NewGuid(), qtyReturned = 1m, condition = "GOOD" },
                },
            });
            first.StatusCode.Should().Be(HttpStatusCode.Created);
            var firstBody = await first.Content.ReadFromJsonAsync<JsonElement>();
            var firstId = firstBody.GetProperty("id").GetGuid();

            // Same idempotency key, different number: the original return,
            // 200 (not 201) — the handler marks the replay with
            // Result<T>.SuccessReplay and the controller returns Ok for it.
            var replay = await client.PostAsJsonAsync("/api/returns", new
            {
                returnNumber = "RET-" + suffix + "-OTHER",
                sourceType = "POS_SALE",
                sourceId = Guid.NewGuid(),
                storeId = Guid.NewGuid(),
                customerId = (Guid?)null,
                reasonCode = "DAMAGED",
                returnDate = "2026-12-04",
                idempotencyKey = "key-" + suffix,
                lines = new[]
                {
                    new { skuId = Guid.NewGuid(), qtyReturned = 1m, condition = "GOOD" },
                },
            });
            replay.StatusCode.Should().Be(HttpStatusCode.OK);
            var replayBody = await replay.Content.ReadFromJsonAsync<JsonElement>();
            replayBody.GetProperty("id").GetGuid().Should().Be(firstId);
            replayBody.GetProperty("returnNumber").GetString().Should().Be("RET-" + suffix);

            // Same number, different key: 409.
            var duplicate = await client.PostAsJsonAsync("/api/returns", new
            {
                returnNumber = "RET-" + suffix,
                sourceType = "POS_SALE",
                sourceId = Guid.NewGuid(),
                storeId = Guid.NewGuid(),
                customerId = (Guid?)null,
                reasonCode = "DAMAGED",
                returnDate = "2026-12-04",
                idempotencyKey = "key-" + suffix + "-other",
                lines = new[]
                {
                    new { skuId = Guid.NewGuid(), qtyReturned = 1m, condition = "GOOD" },
                },
            });
            duplicate.StatusCode.Should().Be(HttpStatusCode.Conflict);
        }
        finally
        {
            await DeleteReturnsDataAsync(_fixture.TenantId);
        }
    }

    [RequiresPostgres]
    public async Task CreateRefund_OverReturnedValue_Returns400_OverHttp()
    {
        using var client = AuthenticatedClient();
        var suffix = Guid.NewGuid().ToString("N")[..8];

        try
        {
            var returnId = await CreateReturnAsync(client, suffix);

            await client.PostAsync($"/api/returns/{returnId}/start-inspection", null);
            await client.PostAsJsonAsync($"/api/returns/{returnId}/inspections", new
            {
                inspector = TestUserId,
                result = "RESTOCK",
                remarks = (string?)null,
            });

            var first = await client.PostAsJsonAsync($"/api/returns/{returnId}/refunds", new
            {
                amount = 100m,
                method = "CASH",
            });
            first.StatusCode.Should().Be(HttpStatusCode.Created);

            // 100 already refunded; a further 250 would exceed 330.
            var over = await client.PostAsJsonAsync($"/api/returns/{returnId}/refunds", new
            {
                amount = 250m,
                method = "CASH",
            });
            over.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        }
        finally
        {
            await DeleteReturnsDataAsync(_fixture.TenantId);
        }
    }

    // -- helpers ---------------------------------------------------------

    private async Task<Guid> CreateReturnAsync(HttpClient client, string suffix,
        decimal qtyReturned = 1m)
    {
        var created = await client.PostAsJsonAsync("/api/returns", new
        {
            returnNumber = "RET-" + suffix,
            sourceType = "POS_SALE",
            sourceId = Guid.NewGuid(),
            storeId = Guid.NewGuid(),
            customerId = (Guid?)null,
            reasonCode = "DAMAGED",
            returnDate = "2026-12-04",
            idempotencyKey = "key-" + suffix,
            lines = new[]
            {
                new
                {
                    skuId = Guid.NewGuid(), qtyReturned, condition = "GOOD",
                    returnedValue = 330m,
                },
            },
        });
        created.StatusCode.Should().Be(HttpStatusCode.Created);
        var body = await created.Content.ReadFromJsonAsync<JsonElement>();
        return body.GetProperty("id").GetGuid();
    }

    /// <summary>
    /// Accounts the return's single line fully (restocked), the guard every
    /// outcome now applies — exchange and refund-process included.
    /// </summary>
    private async Task AccountSingleLineAsync(HttpClient client, Guid returnId,
        decimal qtyRestocked = 1m, decimal qtyDisposed = 0m)
    {
        var lines = await client.GetAsync($"/api/returns/{returnId}/lines");
        var linesBody = await lines.Content.ReadFromJsonAsync<JsonElement>();
        var lineId = linesBody.GetProperty("items")[0].GetProperty("id").GetGuid();
        var updated = await client.PutAsJsonAsync(
            $"/api/returns/{returnId}/lines/{lineId}", new
            {
                condition = "GOOD",
                qtyRestocked,
                qtyDisposed,
            });
        updated.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    private HttpClient AuthenticatedClient()
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue(
                "Bearer", CreateAccessToken("returns.read", "returns.write"));
        return client;
    }

    /// <summary>
    /// Mints a platform JWT the way Identity's JwtTokenService does
    /// (HMAC-SHA256, sub + tenant_id + email + repeated perm claims),
    /// signed with the test key the factory configures the Api to
    /// validate. Returns never mints tokens in production — this is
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

    private static async Task DeleteReturnsDataAsync(Guid tenantId)
    {
        var connectionString = Environment.GetEnvironmentVariable("RETURNS_TEST_CONNECTION");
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
                "return_lines",
                "inspections",
                "refunds",
                "exchanges",
                "returns",
                "outbox_events",
                "inbox_events",
            };

            foreach (var table in tables)
            {
                try
                {
                    using var command = new NpgsqlCommand(
                        $"DELETE FROM returns.{table} WHERE tenant_id = @t", connection);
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

    private sealed class ReturnsApiFactory : WebApplicationFactory<Program>
    {
        private readonly TestFixture _fixture;

        public ReturnsApiFactory(TestFixture fixture)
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
                    Environment.GetEnvironmentVariable("RETURNS_TEST_CONNECTION");
                if (!string.IsNullOrWhiteSpace(connectionString))
                {
                    overrides["ConnectionStrings:Returns"] = connectionString;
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
                    ["ConnectionStrings:Returns"] =
                        "Host=127.0.0.1;Port=1;Database=anaya_returns;Username=postgres;Password=<redacted>",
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
