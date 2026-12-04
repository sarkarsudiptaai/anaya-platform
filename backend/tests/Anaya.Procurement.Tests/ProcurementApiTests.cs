// Dependency: WebApplicationFactory<Program> needs the Procurement API's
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
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.IdentityModel.Tokens;
using Npgsql;
using Xunit;

namespace Anaya.Procurement.Tests;

/// <summary>
/// End-to-end HTTP tests for the Procurement API, running the real
/// application in memory against a real PostgreSQL database. Auth is
/// ENFORCED (blueprint §8: JWT bearer validation + a fallback policy
/// requiring an authenticated user on every controller; [AllowAnonymous]
/// only on /health and /health/ready). Tests mint their own platform JWTs
/// with the test signing key — the same key/issuer/audience the Api
/// validates — so no Identity service or Keycloak is needed: Procurement
/// only validates Identity's tokens, it never logs anyone in.
///
/// The API is pointed at the test database and the fixture tenant by
/// overriding the app's configuration in memory:
///   ConnectionStrings:Procurement = PROCUREMENT_TEST_CONNECTION (only when set)
///   Tenancy:DefaultTenantId      = fixture TenantId
///   Jwt:SigningKey/Issuer/Audience/AccessTokenMinutes/RefreshTokenDays
///     = fixed test values (a signing key of 32+ chars, so startup's
///     fail-fast key check passes without depending on appsettings files).
/// Tokens carry a tenant_id claim equal to the fixture tenant id, so the
/// HttpContextTenantProvider stamps every row with it and the fixture
/// cleanup (plus DeleteProcurementDataAsync below) can remove them. The
/// token's sub claim is a fixed Guid, because the approve and resolve
/// endpoints take the acting user's id from it (never from the body).
///
/// VERIFIED endpoint surface (read from Anaya.Procurement.Api on
/// 2026-12-04 — controllers declare their own explicit routes so the
/// hyphenated paths stay stable):
///   GET  /api/suppliers, /api/purchase-orders, /api/goods-receipts,
///        /api/supplier-invoices, /api/three-way-matches,
///        /api/supplier-returns → 200, body { items, page, pageSize,
///        total } (procurement.read)
///   GET  /api/suppliers/{id}, /api/purchase-orders/{id}, ... → 200
///        (procurement.read)
///   POST /api/suppliers, /api/purchase-orders, /api/goods-receipts,
///        /api/supplier-invoices, /api/supplier-returns → 201, body is
///        the response DTO (procurement.write)
///   PUT  /api/suppliers/{id}, /api/purchase-orders/{id},
///        /api/goods-receipts/{id} → 200 (procurement.write)
///   POST /api/purchase-orders/{id}/approve → 200, approver from the
///        token sub claim; /submit, /cancel, /close → 200
///        (procurement.write)
///   POST /api/goods-receipts/{id}/submit-for-qc, /post, /reject → 200
///        (procurement.write)
///   POST /api/goods-receipts/{id}/lines/{lineId}/qc { passed } → 200
///        (procurement.write)
///   POST /api/supplier-invoices/{id}/match { grnId } → 201, body is the
///        ThreeWayMatchResponse (procurement.write)
///   POST /api/supplier-invoices/{id}/approve, /mark-paid → 200
///        (procurement.write)
///   POST /api/supplier-returns/{id}/approve, /complete → 200
///        (procurement.write)
///   POST /api/three-way-matches/{id}/resolve → 200, resolver from the
///        token sub claim (procurement.write)
///   DELETE /api/suppliers/{id} → 204 on success (procurement.write);
///        409 when in use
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
public sealed class ProcurementApiTests : IClassFixture<TestFixture>, IDisposable
{
    private const string TestSigningKey = "test-signing-key-that-is-long-enough-0123456789";
    private const string TestIssuer = "anaya-test";
    private const string TestAudience = "anaya-test";

    // Fixed acting user: approve/resolve take the user id from the token
    // sub claim, so a fixed Guid lets the tests assert who approved.
    private static readonly Guid TestUserId = Guid.Parse("11111111-1111-1111-1111-111111111111");

    private readonly TestFixture _fixture;
    private readonly ProcurementApiFactory _factory;

    public ProcurementApiTests(TestFixture fixture)
    {
        _fixture = fixture;
        _factory = new ProcurementApiFactory(fixture);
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
    public async Task ListSuppliers_Anonymous_Returns401()
    {
        using var client = _factory.CreateClient();

        var response = await client.GetAsync("/api/suppliers");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task CreateSupplier_Anonymous_Returns401()
    {
        using var client = _factory.CreateClient();

        var response = await client.PostAsJsonAsync("/api/suppliers", new
        {
            code = $"SUP-{Guid.NewGuid():N}",
            name = "Test Supplier",
        });

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task CreateSupplier_WithReadOnlyToken_Returns403()
    {
        using var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", CreateAccessToken("procurement.read"));

        var response = await client.PostAsJsonAsync("/api/suppliers", new
        {
            code = $"SUP-{Guid.NewGuid():N}",
            name = "Test Supplier",
        });

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [RequiresPostgres]
    public async Task ListSuppliers_WithReadWriteToken_Returns200Envelope()
    {
        using var client = AuthenticatedClient();

        var response = await client.GetAsync("/api/suppliers?page=1&pageSize=20");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        body.TryGetProperty("items", out var items).Should().BeTrue();
        items.ValueKind.Should().Be(JsonValueKind.Array);
        body.GetProperty("page").GetInt32().Should().Be(1);
        body.GetProperty("pageSize").GetInt32().Should().Be(20);
        body.GetProperty("total").GetInt32().Should().BeGreaterThanOrEqualTo(0);
    }

    [RequiresPostgres]
    public async Task FullFlow_Supplier_Po_Approve_Grn_Qc_Post_Invoice_Match()
    {
        // Mirrors the exit-check Swagger flow: supplier → PO → approve →
        // submit → GRN → submit for QC → QC pass → post → invoice → match.
        using var client = AuthenticatedClient();

        try
        {
            var supplierId = await CreateSupplierAsync(client);
            var skuId = Guid.NewGuid();
            var (poId, poLineId) = await CreatePurchaseOrderAsync(client, supplierId, skuId, 10m, 99m);

            var approveResponse = await client.PostAsync(
                $"/api/purchase-orders/{poId}/approve", content: null);
            approveResponse.StatusCode.Should().Be(HttpStatusCode.OK);
            var approved = await approveResponse.Content.ReadFromJsonAsync<JsonElement>();
            approved.GetProperty("status").GetString().Should().Be("DRAFT");
            approved.GetProperty("approvedBy").GetGuid().Should().Be(TestUserId);

            var submitResponse = await client.PostAsync(
                $"/api/purchase-orders/{poId}/submit", content: null);
            submitResponse.StatusCode.Should().Be(HttpStatusCode.OK);
            var submitted = await submitResponse.Content.ReadFromJsonAsync<JsonElement>();
            submitted.GetProperty("status").GetString().Should().Be("SENT");

            var grnResponse = await client.PostAsJsonAsync("/api/goods-receipts", new
            {
                grnNumber = $"GRN-{Guid.NewGuid():N}",
                poId,
                storeId = Guid.NewGuid(),
                receivedDate = "2026-12-04",
                idempotencyKey = (string?)null,
                lines = new[]
                {
                    new
                    {
                        poLineId,
                        skuId,
                        qtyReceived = 10m,
                        qtyAccepted = 10m,
                        batchId = (string?)null,
                    },
                },
            });
            grnResponse.StatusCode.Should().Be(HttpStatusCode.Created);
            var grn = await grnResponse.Content.ReadFromJsonAsync<JsonElement>();
            var grnId = grn.GetProperty("id").GetGuid();
            grn.GetProperty("status").GetString().Should().Be("DRAFT");
            var grnLineId = grn.GetProperty("lines")[0].GetProperty("id").GetGuid();

            var qcSubmitResponse = await client.PostAsync(
                $"/api/goods-receipts/{grnId}/submit-for-qc", content: null);
            qcSubmitResponse.StatusCode.Should().Be(HttpStatusCode.OK);
            var qcSubmitted = await qcSubmitResponse.Content.ReadFromJsonAsync<JsonElement>();
            qcSubmitted.GetProperty("status").GetString().Should().Be("QC_PENDING");

            var qcResponse = await client.PostAsJsonAsync(
                $"/api/goods-receipts/{grnId}/lines/{grnLineId}/qc", new { passed = true });
            qcResponse.StatusCode.Should().Be(HttpStatusCode.OK);
            var qcLine = await qcResponse.Content.ReadFromJsonAsync<JsonElement>();
            qcLine.GetProperty("qcStatus").GetString().Should().Be("PASS");

            var postResponse = await client.PostAsync(
                $"/api/goods-receipts/{grnId}/post", content: null);
            postResponse.StatusCode.Should().Be(HttpStatusCode.OK);
            var posted = await postResponse.Content.ReadFromJsonAsync<JsonElement>();
            posted.GetProperty("status").GetString().Should().Be("POSTED");

            // The posted receipt flowed the quantities into the PO, so the
            // order is now fully received.
            var getPoResponse = await client.GetAsync($"/api/purchase-orders/{poId}");
            getPoResponse.StatusCode.Should().Be(HttpStatusCode.OK);
            var fetchedPo = await getPoResponse.Content.ReadFromJsonAsync<JsonElement>();
            fetchedPo.GetProperty("status").GetString().Should().Be("RECEIVED");

            var invoiceResponse = await client.PostAsJsonAsync("/api/supplier-invoices", new
            {
                invoiceNumber = $"INV-SUP-{Guid.NewGuid():N}",
                supplierId,
                poId,
                invoiceDate = "2026-12-04",
                amount = 990m,
                taxAmount = 0m,
            });
            invoiceResponse.StatusCode.Should().Be(HttpStatusCode.Created);
            var invoice = await invoiceResponse.Content.ReadFromJsonAsync<JsonElement>();
            var invoiceId = invoice.GetProperty("id").GetGuid();
            invoice.GetProperty("status").GetString().Should().Be("RECEIVED");

            // 10 accepted × ₹99 = ₹990 expected, invoice ₹990 → variance 0.
            var matchResponse = await client.PostAsJsonAsync(
                $"/api/supplier-invoices/{invoiceId}/match", new { grnId });
            matchResponse.StatusCode.Should().Be(HttpStatusCode.Created);
            var match = await matchResponse.Content.ReadFromJsonAsync<JsonElement>();
            match.GetProperty("status").GetString().Should().Be("MATCHED");
            match.GetProperty("varianceAmount").GetDecimal().Should().Be(0m);

            // Outbox rows for the created PO and the posted GRN must carry
            // the entity's own id — the Guid.Empty regression proven
            // end-to-end through the real DbContext. Status is NOT
            // asserted: the relay worker may already have flipped the row
            // to PUBLISHED by the time this query runs.
            var poOutbox = await CountOutboxRowsAsync(poId, "ProcurementPurchaseOrderCreated");
            poOutbox.Should().Be(1);
            var grnOutbox = await CountOutboxRowsAsync(grnId, "ProcurementGoodsReceived");
            grnOutbox.Should().Be(1);
        }
        finally
        {
            await DeleteProcurementDataAsync(_fixture.TenantId);
        }
    }

    [RequiresPostgres]
    public async Task CreatePurchaseOrder_WithUnknownSupplier_Returns400()
    {
        using var client = AuthenticatedClient();

        var response = await client.PostAsJsonAsync("/api/purchase-orders", new
        {
            poNumber = $"PO-{Guid.NewGuid():N}",
            supplierId = Guid.NewGuid(),
            storeId = Guid.NewGuid(),
            orderDate = "2026-12-04",
            expectedDate = (string?)null,
            idempotencyKey = (string?)null,
            lines = new[]
            {
                new
                {
                    skuId = Guid.NewGuid(),
                    uomId = (Guid?)null,
                    qtyOrdered = 10m,
                    unitCost = 99m,
                },
            },
        });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [RequiresPostgres]
    public async Task GetPurchaseOrderById_WithUnknownId_Returns404()
    {
        using var client = AuthenticatedClient();

        var response = await client.GetAsync($"/api/purchase-orders/{Guid.NewGuid()}");

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [RequiresPostgres]
    public async Task MatchInvoice_WithWrongAmount_Returns201Mismatch()
    {
        using var client = AuthenticatedClient();

        try
        {
            var supplierId = await CreateSupplierAsync(client);
            var skuId = Guid.NewGuid();
            var (poId, poLineId) = await CreatePurchaseOrderAsync(client, supplierId, skuId, 10m, 99m);
            await client.PostAsync($"/api/purchase-orders/{poId}/approve", content: null);
            await client.PostAsync($"/api/purchase-orders/{poId}/submit", content: null);
            var grnId = await CreateAndPostGrnAsync(client, poId, poLineId, skuId, 10m, 10m);

            // Invoice ₹1,000 against ₹990 expected → variance +₹10.
            var invoiceResponse = await client.PostAsJsonAsync("/api/supplier-invoices", new
            {
                invoiceNumber = $"INV-SUP-{Guid.NewGuid():N}",
                supplierId,
                poId,
                invoiceDate = "2026-12-04",
                amount = 1000m,
                taxAmount = 0m,
            });
            invoiceResponse.StatusCode.Should().Be(HttpStatusCode.Created);
            var invoice = await invoiceResponse.Content.ReadFromJsonAsync<JsonElement>();
            var invoiceId = invoice.GetProperty("id").GetGuid();

            var matchResponse = await client.PostAsJsonAsync(
                $"/api/supplier-invoices/{invoiceId}/match", new { grnId });
            matchResponse.StatusCode.Should().Be(HttpStatusCode.Created);
            var match = await matchResponse.Content.ReadFromJsonAsync<JsonElement>();
            match.GetProperty("status").GetString().Should().Be("MISMATCH");
            match.GetProperty("varianceAmount").GetDecimal().Should().Be(10m);
        }
        finally
        {
            await DeleteProcurementDataAsync(_fixture.TenantId);
        }
    }

    [RequiresPostgres]
    public async Task ApprovePurchaseOrder_InWrongState_Returns400()
    {
        using var client = AuthenticatedClient();

        try
        {
            var supplierId = await CreateSupplierAsync(client);
            var (poId, _) = await CreatePurchaseOrderAsync(client, supplierId, Guid.NewGuid(), 10m, 99m);
            var approveResponse = await client.PostAsync(
                $"/api/purchase-orders/{poId}/approve", content: null);
            approveResponse.StatusCode.Should().Be(HttpStatusCode.OK);
            var submitResponse = await client.PostAsync(
                $"/api/purchase-orders/{poId}/submit", content: null);
            submitResponse.StatusCode.Should().Be(HttpStatusCode.OK);

            // Already SENT — approving again is a state violation.
            var secondApprove = await client.PostAsync(
                $"/api/purchase-orders/{poId}/approve", content: null);

            secondApprove.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        }
        finally
        {
            await DeleteProcurementDataAsync(_fixture.TenantId);
        }
    }

    [RequiresPostgres]
    public async Task DeleteSupplier_UsedByPurchaseOrder_Returns409()
    {
        using var client = AuthenticatedClient();

        try
        {
            var supplierId = await CreateSupplierAsync(client);
            await CreatePurchaseOrderAsync(client, supplierId, Guid.NewGuid(), 10m, 99m);

            var response = await client.DeleteAsync($"/api/suppliers/{supplierId}");

            response.StatusCode.Should().Be(HttpStatusCode.Conflict);
        }
        finally
        {
            await DeleteProcurementDataAsync(_fixture.TenantId);
        }
    }

    [RequiresPostgres]
    public async Task DeleteSupplier_WhenUnused_Returns204()
    {
        using var client = AuthenticatedClient();

        try
        {
            var supplierId = await CreateSupplierAsync(client);

            var deleteResponse = await client.DeleteAsync($"/api/suppliers/{supplierId}");

            deleteResponse.StatusCode.Should().Be(HttpStatusCode.NoContent);

            var getResponse = await client.GetAsync($"/api/suppliers/{supplierId}");
            getResponse.StatusCode.Should().Be(HttpStatusCode.NotFound);
        }
        finally
        {
            await DeleteProcurementDataAsync(_fixture.TenantId);
        }
    }

    // -- helpers ---------------------------------------------------------

    private HttpClient AuthenticatedClient()
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue(
                "Bearer", CreateAccessToken("procurement.read", "procurement.write"));
        return client;
    }

    /// <summary>
    /// Mints a platform JWT the way Identity's JwtTokenService does
    /// (HMAC-SHA256, sub + tenant_id + email + repeated perm claims),
    /// signed with the test key the factory configures the Api to
    /// validate. Procurement never mints tokens in production — this is
    /// test-only, mirroring the token Identity issues. The sub claim is
    /// the fixed TestUserId so approve/resolve attribution is
    /// deterministic.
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

    private static async Task<Guid> CreateSupplierAsync(HttpClient client)
    {
        var response = await client.PostAsJsonAsync("/api/suppliers", new
        {
            code = $"SUP-{Guid.NewGuid():N}",
            name = "Anaya Wholesale",
            gstin = (string?)null,
            contactJson = (string?)null,
            paymentTerms = "NET 30",
        });
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return body.GetProperty("id").GetGuid();
    }

    private static async Task<(Guid PurchaseOrderId, Guid PurchaseOrderLineId)> CreatePurchaseOrderAsync(
        HttpClient client, Guid supplierId, Guid skuId, decimal qty, decimal unitCost)
    {
        var response = await client.PostAsJsonAsync("/api/purchase-orders", new
        {
            poNumber = $"PO-{Guid.NewGuid():N}",
            supplierId,
            storeId = Guid.NewGuid(),
            orderDate = "2026-12-04",
            expectedDate = (string?)null,
            idempotencyKey = (string?)null,
            lines = new[]
            {
                new
                {
                    skuId,
                    uomId = (Guid?)null,
                    qtyOrdered = qty,
                    unitCost,
                },
            },
        });
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        var poId = body.GetProperty("id").GetGuid();
        var lineId = body.GetProperty("lines")[0].GetProperty("id").GetGuid();
        return (poId, lineId);
    }

    /// <summary>
    /// Creates a GRN for the given PO line, submits it for QC, passes QC
    /// on its single line and posts it. Returns the GRN id.
    /// </summary>
    private static async Task<Guid> CreateAndPostGrnAsync(
        HttpClient client, Guid poId, Guid poLineId, Guid skuId, decimal qtyReceived, decimal qtyAccepted)
    {
        var grnResponse = await client.PostAsJsonAsync("/api/goods-receipts", new
        {
            grnNumber = $"GRN-{Guid.NewGuid():N}",
            poId,
            storeId = Guid.NewGuid(),
            receivedDate = "2026-12-04",
            idempotencyKey = (string?)null,
            lines = new[]
            {
                new
                {
                    poLineId,
                    skuId,
                    qtyReceived,
                    qtyAccepted,
                    batchId = (string?)null,
                },
            },
        });
        grnResponse.StatusCode.Should().Be(HttpStatusCode.Created);
        var grn = await grnResponse.Content.ReadFromJsonAsync<JsonElement>();
        var grnId = grn.GetProperty("id").GetGuid();
        var lineId = grn.GetProperty("lines")[0].GetProperty("id").GetGuid();

        var qcSubmit = await client.PostAsync(
            $"/api/goods-receipts/{grnId}/submit-for-qc", content: null);
        qcSubmit.StatusCode.Should().Be(HttpStatusCode.OK);

        var qc = await client.PostAsJsonAsync(
            $"/api/goods-receipts/{grnId}/lines/{lineId}/qc", new { passed = true });
        qc.StatusCode.Should().Be(HttpStatusCode.OK);

        var post = await client.PostAsync($"/api/goods-receipts/{grnId}/post", content: null);
        post.StatusCode.Should().Be(HttpStatusCode.OK);

        return grnId;
    }

    /// <summary>
    /// Counts outbox rows for one aggregate id and event type, through a
    /// direct connection (not through the API).
    /// </summary>
    private async Task<long> CountOutboxRowsAsync(Guid aggregateId, string eventType)
    {
        var connectionString = Environment.GetEnvironmentVariable("PROCUREMENT_TEST_CONNECTION");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return -1;
        }

        using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        using var command = new NpgsqlCommand(
            "SELECT COUNT(*) FROM procurement.outbox_events " +
            "WHERE tenant_id = @t AND aggregate_id = @a AND event_type = @e",
            connection);
        command.Parameters.AddWithValue("t", _fixture.TenantId);
        command.Parameters.AddWithValue("a", aggregateId);
        command.Parameters.AddWithValue("e", eventType);
        var count = await command.ExecuteScalarAsync();
        return (long)count!;
    }

    /// <summary>
    /// Deletes every row belonging to one tenant, FK-safe order. The
    /// fixture's Dispose only covers rows stamped with the fixture tenant
    /// id — this is the same set, called eagerly so one test's rows never
    /// leak into the next test's counts.
    /// </summary>
    private static async Task DeleteProcurementDataAsync(Guid tenantId)
    {
        var connectionString = Environment.GetEnvironmentVariable("PROCUREMENT_TEST_CONNECTION");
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
                "supplier_returns",
                "three_way_matches",
                "supplier_invoices",
                "goods_receipt_lines",
                "goods_receipts",
                "purchase_order_lines",
                "purchase_orders",
                "suppliers",
                "outbox_events",
                "inbox_events",
            };

            foreach (var table in tables)
            {
                try
                {
                    using var command = new NpgsqlCommand(
                        $"DELETE FROM procurement.{table} WHERE tenant_id = @t", connection);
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
    /// The test web host, with the connection string, tenant and JWT
    /// values overridden in memory so the real Program starts against the
    /// test database. The connection-string override is only added when
    /// PROCUREMENT_TEST_CONNECTION is set, so the no-database health and
    /// auth tests can run without it.
    /// </summary>
    private sealed class ProcurementApiFactory : WebApplicationFactory<Program>
    {
        private readonly TestFixture _fixture;

        public ProcurementApiFactory(TestFixture fixture)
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
                    Environment.GetEnvironmentVariable("PROCUREMENT_TEST_CONNECTION");
                if (!string.IsNullOrWhiteSpace(connectionString))
                {
                    overrides["ConnectionStrings:Procurement"] = connectionString;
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
                    ["ConnectionStrings:Procurement"] =
                        "Host=127.0.0.1;Port=1;Database=anaya_procurement;Username=postgres;Password=postgres;Timeout=2;CommandTimeout=2",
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
