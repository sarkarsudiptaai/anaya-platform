// Dependency: WebApplicationFactory<Program> needs the GST API's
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
using Anaya.GST.Infrastructure;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.IdentityModel.Tokens;
using Npgsql;
using Xunit;

namespace Anaya.GST.Tests;

/// <summary>
/// End-to-end HTTP tests for the GST API, running the real application
/// in memory against a real PostgreSQL database. Auth is ENFORCED
/// (blueprint §8: JWT bearer <redacted> a fallback policy requiring an
/// authenticated user on every controller; [AllowAnonymous] only on
/// /health and /health/ready). Tests mint their own platform JWTs with
/// the test signing key — the same key/issuer/audience the Api
/// validates — so no Identity service or Keycloak is needed: GST only
/// validates Identity's tokens, it never logs anyone in.
///
/// The API is pointed at the test database and the fixture tenant by
/// overriding the app's configuration in memory:
///   ConnectionStrings:Gst           = GST_TEST_CONNECTION (only when set)
///   Tenancy:DefaultTenantId         = fixture TenantId
///   Jwt:SigningKey/Issuer/Audience/AccessTokenMinutes/RefreshTokenDays
///     = fixed test values (a signing key of 32+ chars, so startup's
///     fail-fast key check passes without depending on appsettings files).
/// Tokens carry a tenant_id claim equal to the fixture tenant id, so the
/// HttpContextTenantProvider stamps every row with it and the fixture
/// cleanup (plus DeleteGstDataAsync below) can remove them. The
/// token's sub claim is a fixed Guid.
///
/// The full-flow test drives the whole GST lifecycle over HTTP: filing →
/// file → e-invoice → e-way bill → ledger entry → ITC claim (with the cap
/// refused above the ledger) → reconciliation → mark-difference → resolve
/// (ResolvedBy is the token's sub claim), checking the outbox rows at the
/// end. Separate tests drive the filing flow (update, duplicate 409,
/// delete guards), the e-invoice flow (cancel, cancel-again 400,
/// duplicate IRN 409), the e-way bill flow (mark-expired, cancel-after-
/// expired 400), the ITC reversal flow, and the reconciliation delete
/// guards.
///
/// VERIFIED endpoint surface (read from Anaya.GST.Api on 2026-12-04 —
/// controllers declare their own explicit routes):
///   GET  /api/gst-filings → 200, body { items, page, pageSize, total }
///        (gst.read)
///   GET  /api/gst-filings/{id} → 200 (gst.read)
///   POST /api/gst-filings → 201, body is the response DTO (gst.write)
///   PUT  /api/gst-filings/{id} → 200 (gst.write)
///   POST /api/gst-filings/{id}/file → 200 (gst.write)
///   DELETE /api/gst-filings/{id} → 204 (gst.write)
///   GET  /api/e-invoices → 200 (gst.read)
///   GET  /api/e-invoices/{id} → 200 (gst.read)
///   POST /api/e-invoices → 201 (gst.write)
///   POST /api/e-invoices/{id}/cancel → 200 (gst.write)
///   GET  /api/e-way-bills → 200 (gst.read)
///   GET  /api/e-way-bills/{id} → 200 (gst.read)
///   POST /api/e-way-bills → 201 (gst.write)
///   POST /api/e-way-bills/{id}/cancel → 200 (gst.write)
///   POST /api/e-way-bills/{id}/mark-expired → 200 (gst.write)
///   GET  /api/gst-ledger-entries → 200 (gst.read)
///   GET  /api/gst-ledger-entries/{id} → 200 (gst.read)
///   POST /api/gst-ledger-entries → 201 (gst.write)
///   GET  /api/itc-claims → 200 (gst.read)
///   GET  /api/itc-claims/{id} → 200 (gst.read)
///   POST /api/itc-claims → 201 (gst.write)
///   POST /api/itc-claims/{id}/reverse → 200 (gst.write)
///   GET  /api/reconciliations → 200 (gst.read)
///   GET  /api/reconciliations/{id} → 200 (gst.read)
///   POST /api/reconciliations → 201 (gst.write)
///   POST /api/reconciliations/{id}/mark-matched → 200 (gst.write)
///   POST /api/reconciliations/{id}/mark-difference → 200 (gst.write)
///   POST /api/reconciliations/{id}/resolve → 200 (gst.write)
///   DELETE /api/reconciliations/{id} → 204 (gst.write)
///   Status mapping: validation → 400, not_found → 404, conflict → 409,
///   missing/invalid token → 401, authenticated but lacking the
///   permission → 403.
///   Request bodies are the *Request records, camelCase JSON, exactly as
///   the exit-check Swagger flow sends them. Filing periods, IRNs and
///   e-way bill numbers are unique per tenant, so every test uses a fresh
///   value per run.
/// Tests that touch data need PostgreSQL — see
/// <see cref="RequiresPostgresAttribute"/> and tests/README.md. The health
/// and anonymous/forbidden tests need no database: auth runs before any
/// handler touches it.
/// </summary>
public sealed class GstApiTests : IClassFixture<TestFixture>, IDisposable
{
    private const string TestSigningKey = "test-signing-key-that-is-long-enough-0123456789";
    private const string TestIssuer = "anaya-test";
    private const string TestAudience = "anaya-test";

    // Fixed acting user: the token sub claim is the acting user's id.
    private static readonly Guid TestUserId = Guid.Parse("11111111-1111-1111-1111-111111111111");

    private readonly TestFixture _fixture;
    private readonly GstApiFactory _factory;

    public GstApiTests(TestFixture fixture)
    {
        _fixture = fixture;
        _factory = new GstApiFactory(fixture);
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
    public async Task Anonymous_ListGstFilings_Returns401()
    {
        using var client = _factory.CreateClient();

        var response = await client.GetAsync("/api/gst-filings");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Anonymous_GetEInvoice_Returns401()
    {
        using var client = _factory.CreateClient();

        var response = await client.GetAsync($"/api/e-invoices/{Guid.NewGuid()}");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task ReadOnlyToken_CreateGstFiling_Returns403()
    {
        using var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", CreateAccessToken("gst.read"));

        var response = await client.PostAsJsonAsync("/api/gst-filings", new
        {
            returnType = "GSTR1",
            period = "2026-11",
        });

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task CreateGstFiling_InvalidBody_Returns400()
    {
        using var client = AuthenticatedClient();

        var response = await client.PostAsJsonAsync("/api/gst-filings", new
        {
            returnType = "",
            period = "2026-11",
        });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [RequiresPostgres]
    public async Task FullFlow_OverHttp_Filing_File_EInvoice_EWayBill_Ledger_Itc_Reconciliation()
    {
        var period = "2026-" + Guid.NewGuid().ToString("N")[..4];
        var supplierInvoiceId = Guid.NewGuid();
        var invoiceId = Guid.NewGuid();

        try
        {
            using var client = AuthenticatedClient();

            // Filing → file.
            var filing = await client.PostAsJsonAsync("/api/gst-filings", new
            {
                returnType = "GSTR3B",
                period,
            });
            filing.StatusCode.Should().Be(HttpStatusCode.Created);
            var filingBody = await filing.Content.ReadFromJsonAsync<JsonElement>();
            filingBody.GetProperty("status").GetString().Should().Be("DRAFT");
            var filingId = filingBody.GetProperty("id").GetGuid();

            var filed = await client.PostAsync($"/api/gst-filings/{filingId}/file", null);
            filed.StatusCode.Should().Be(HttpStatusCode.OK);
            var filedBody = await filed.Content.ReadFromJsonAsync<JsonElement>();
            filedBody.GetProperty("status").GetString().Should().Be("FILED");
            filedBody.GetProperty("filedAt").ValueKind.Should().NotBe(JsonValueKind.Null);

            // E-invoice → cancel is covered by the dedicated flow; here the
            // invoice stays GENERATED.
            var eInvoice = await client.PostAsJsonAsync("/api/e-invoices", new
            {
                invoiceId,
                irn = "IRN-" + Guid.NewGuid().ToString("N")[..8],
                ackNumber = "ACK-1",
                ackDate = (DateTimeOffset?)null,
            });
            eInvoice.StatusCode.Should().Be(HttpStatusCode.Created);
            var eInvoiceBody = await eInvoice.Content.ReadFromJsonAsync<JsonElement>();
            eInvoiceBody.GetProperty("status").GetString().Should().Be("GENERATED");

            // E-way bill.
            var eWayBill = await client.PostAsJsonAsync("/api/e-way-bills", new
            {
                documentType = "INVOICE",
                documentId = invoiceId,
                ewbNumber = "EWB-" + Guid.NewGuid().ToString("N")[..8],
                validFrom = (DateTimeOffset?)null,
                validTo = (DateTimeOffset?)null,
            });
            eWayBill.StatusCode.Should().Be(HttpStatusCode.Created);
            var eWayBillBody = await eWayBill.Content.ReadFromJsonAsync<JsonElement>();
            eWayBillBody.GetProperty("status").GetString().Should().Be("ACTIVE");

            // Ledger entry stating 1000 claimable ITC for the supplier invoice.
            var ledger = await client.PostAsJsonAsync("/api/gst-ledger-entries", new
            {
                documentId = supplierInvoiceId,
                documentType = "PURCHASE_INVOICE",
                cgst = 0m,
                sgst = 0m,
                igst = 0m,
                itcClaimed = 1000m,
                period,
            });
            ledger.StatusCode.Should().Be(HttpStatusCode.Created);

            // ITC claim above the ledger is refused; within it succeeds.
            var overClaim = await client.PostAsJsonAsync("/api/itc-claims", new
            {
                supplierInvoiceId,
                itcAmount = 1000.01m,
            });
            overClaim.StatusCode.Should().Be(HttpStatusCode.BadRequest);

            var claim = await client.PostAsJsonAsync("/api/itc-claims", new
            {
                supplierInvoiceId,
                itcAmount = 600m,
            });
            claim.StatusCode.Should().Be(HttpStatusCode.Created);
            var claimBody = await claim.Content.ReadFromJsonAsync<JsonElement>();
            claimBody.GetProperty("status").GetString().Should().Be("CLAIMED");
            claimBody.GetProperty("itcAmount").GetDecimal().Should().Be(600m);

            // Reconciliation → difference → resolve by the token's user.
            var run = await client.PostAsJsonAsync("/api/reconciliations", new
            {
                reconType = "GST",
                period,
            });
            run.StatusCode.Should().Be(HttpStatusCode.Created);
            var runBody = await run.Content.ReadFromJsonAsync<JsonElement>();
            runBody.GetProperty("status").GetString().Should().Be("OPEN");
            var runId = runBody.GetProperty("id").GetGuid();

            var differed = await client.PostAsJsonAsync(
                $"/api/reconciliations/{runId}/mark-difference", new
                {
                    differenceAmount = 75m,
                });
            differed.StatusCode.Should().Be(HttpStatusCode.OK);
            var differedBody = await differed.Content.ReadFromJsonAsync<JsonElement>();
            differedBody.GetProperty("status").GetString().Should().Be("DIFFERENCE");
            differedBody.GetProperty("differenceAmount").GetDecimal().Should().Be(75m);

            var resolved = await client.PostAsync($"/api/reconciliations/{runId}/resolve", null);
            resolved.StatusCode.Should().Be(HttpStatusCode.OK);
            var resolvedBody = await resolved.Content.ReadFromJsonAsync<JsonElement>();
            resolvedBody.GetProperty("status").GetString().Should().Be("MATCHED");
            resolvedBody.GetProperty("differenceAmount").GetDecimal().Should().Be(0m);
            resolvedBody.GetProperty("resolvedBy").GetGuid().Should().Be(TestUserId);

            // The outbox rows were written in the same transactions.
            using var db = _fixture.CreateDbContext();
            var outboxRows = await db.OutboxEvents
                .Where(e => e.TenantId == _fixture.TenantId)
                .ToListAsync();
            outboxRows.Should().Contain(e => e.EventType == "GstFilingCreated");
            outboxRows.Should().Contain(e => e.EventType == "GstFilingSubmitted");
            outboxRows.Should().Contain(e => e.EventType == "EInvoiceIssued");
            outboxRows.Should().Contain(e => e.EventType == "EWayBillGenerated");
            outboxRows.Should().Contain(e => e.EventType == "GstLedgerEntryRecorded");
            outboxRows.Should().Contain(e => e.EventType == "ItcClaimed");
            outboxRows.Should().Contain(e => e.EventType == "ReconciliationCreated");
            outboxRows.Should().Contain(e => e.EventType == "ReconciliationDifferenceFound");
            outboxRows.Should().Contain(e => e.EventType == "ReconciliationMatched");
            outboxRows.Should().OnlyContain(e => e.Status == "PENDING");
        }
        finally
        {
            await DeleteGstDataAsync(_fixture.TenantId);
        }
    }

    [RequiresPostgres]
    public async Task GstFilingFlow_Update_Duplicate_DeleteGuards()
    {
        var period = "2026-" + Guid.NewGuid().ToString("N")[..4];

        try
        {
            using var client = AuthenticatedClient();

            var created = await client.PostAsJsonAsync("/api/gst-filings", new
            {
                returnType = "GSTR1",
                period,
            });
            created.StatusCode.Should().Be(HttpStatusCode.Created);
            var body = await created.Content.ReadFromJsonAsync<JsonElement>();
            var filingId = body.GetProperty("id").GetGuid();

            // Duplicate (return type, period) → 409.
            var duplicate = await client.PostAsJsonAsync("/api/gst-filings", new
            {
                returnType = "GSTR1",
                period,
            });
            duplicate.StatusCode.Should().Be(HttpStatusCode.Conflict);

            // Update the period while DRAFT.
            var updated = await client.PutAsJsonAsync($"/api/gst-filings/{filingId}", new
            {
                period = period + "-X",
            });
            updated.StatusCode.Should().Be(HttpStatusCode.OK);
            var updatedBody = await updated.Content.ReadFromJsonAsync<JsonElement>();
            updatedBody.GetProperty("period").GetString().Should().Be(period + "-X");

            // File it: a FILED return is never edited or deleted.
            var filed = await client.PostAsync($"/api/gst-filings/{filingId}/file", null);
            filed.StatusCode.Should().Be(HttpStatusCode.OK);

            var editFiled = await client.PutAsJsonAsync($"/api/gst-filings/{filingId}", new
            {
                period,
            });
            editFiled.StatusCode.Should().Be(HttpStatusCode.Conflict);

            var deleteFiled = await client.DeleteAsync($"/api/gst-filings/{filingId}");
            deleteFiled.StatusCode.Should().Be(HttpStatusCode.Conflict);

            // A DRAFT filing deletes cleanly.
            var draft = await client.PostAsJsonAsync("/api/gst-filings", new
            {
                returnType = "GSTR3B",
                period,
            });
            draft.StatusCode.Should().Be(HttpStatusCode.Created);
            var draftBody = await draft.Content.ReadFromJsonAsync<JsonElement>();
            var draftId = draftBody.GetProperty("id").GetGuid();

            var deleted = await client.DeleteAsync($"/api/gst-filings/{draftId}");
            deleted.StatusCode.Should().Be(HttpStatusCode.NoContent);

            var gone = await client.GetAsync($"/api/gst-filings/{draftId}");
            gone.StatusCode.Should().Be(HttpStatusCode.NotFound);
        }
        finally
        {
            await DeleteGstDataAsync(_fixture.TenantId);
        }
    }

    [RequiresPostgres]
    public async Task EInvoiceFlow_Cancel_CancelAgain_DuplicateIrn()
    {
        var irn = "IRN-" + Guid.NewGuid().ToString("N")[..8];

        try
        {
            using var client = AuthenticatedClient();

            var created = await client.PostAsJsonAsync("/api/e-invoices", new
            {
                invoiceId = Guid.NewGuid(),
                irn,
                ackNumber = (string?)null,
                ackDate = (DateTimeOffset?)null,
            });
            created.StatusCode.Should().Be(HttpStatusCode.Created);
            var body = await created.Content.ReadFromJsonAsync<JsonElement>();
            var invoiceId = body.GetProperty("id").GetGuid();

            var duplicate = await client.PostAsJsonAsync("/api/e-invoices", new
            {
                invoiceId = Guid.NewGuid(),
                irn,
                ackNumber = (string?)null,
                ackDate = (DateTimeOffset?)null,
            });
            duplicate.StatusCode.Should().Be(HttpStatusCode.Conflict);

            var cancelled = await client.PostAsync($"/api/e-invoices/{invoiceId}/cancel", null);
            cancelled.StatusCode.Should().Be(HttpStatusCode.OK);
            var cancelledBody = await cancelled.Content.ReadFromJsonAsync<JsonElement>();
            cancelledBody.GetProperty("status").GetString().Should().Be("CANCELLED");

            var again = await client.PostAsync($"/api/e-invoices/{invoiceId}/cancel", null);
            again.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        }
        finally
        {
            await DeleteGstDataAsync(_fixture.TenantId);
        }
    }

    [RequiresPostgres]
    public async Task EWayBillFlow_MarkExpired_CancelAfterExpired()
    {
        try
        {
            using var client = AuthenticatedClient();

            var created = await client.PostAsJsonAsync("/api/e-way-bills", new
            {
                documentType = "DELIVERY",
                documentId = Guid.NewGuid(),
                ewbNumber = "EWB-" + Guid.NewGuid().ToString("N")[..8],
                validFrom = (DateTimeOffset?)null,
                validTo = (DateTimeOffset?)null,
            });
            created.StatusCode.Should().Be(HttpStatusCode.Created);
            var body = await created.Content.ReadFromJsonAsync<JsonElement>();
            var billId = body.GetProperty("id").GetGuid();

            var expired = await client.PostAsync($"/api/e-way-bills/{billId}/mark-expired", null);
            expired.StatusCode.Should().Be(HttpStatusCode.OK);
            var expiredBody = await expired.Content.ReadFromJsonAsync<JsonElement>();
            expiredBody.GetProperty("status").GetString().Should().Be("EXPIRED");

            var cancel = await client.PostAsync($"/api/e-way-bills/{billId}/cancel", null);
            cancel.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        }
        finally
        {
            await DeleteGstDataAsync(_fixture.TenantId);
        }
    }

    [RequiresPostgres]
    public async Task ItcClaimFlow_Reverse_FreesAmountForFreshClaim()
    {
        var supplierInvoiceId = Guid.NewGuid();
        var period = "2026-" + Guid.NewGuid().ToString("N")[..4];

        try
        {
            using var client = AuthenticatedClient();

            var ledger = await client.PostAsJsonAsync("/api/gst-ledger-entries", new
            {
                documentId = supplierInvoiceId,
                documentType = "PURCHASE_INVOICE",
                cgst = 0m,
                sgst = 0m,
                igst = 0m,
                itcClaimed = 1000m,
                period,
            });
            ledger.StatusCode.Should().Be(HttpStatusCode.Created);

            var first = await client.PostAsJsonAsync("/api/itc-claims", new
            {
                supplierInvoiceId,
                itcAmount = 600m,
            });
            first.StatusCode.Should().Be(HttpStatusCode.Created);
            var firstBody = await first.Content.ReadFromJsonAsync<JsonElement>();
            var claimId = firstBody.GetProperty("id").GetGuid();

            var reversed = await client.PostAsync($"/api/itc-claims/{claimId}/reverse", null);
            reversed.StatusCode.Should().Be(HttpStatusCode.OK);
            var reversedBody = await reversed.Content.ReadFromJsonAsync<JsonElement>();
            reversedBody.GetProperty("status").GetString().Should().Be("REVERSED");

            var second = await client.PostAsJsonAsync("/api/itc-claims", new
            {
                supplierInvoiceId,
                itcAmount = 600m,
            });
            second.StatusCode.Should().Be(HttpStatusCode.Created);

            var again = await client.PostAsync($"/api/itc-claims/{claimId}/reverse", null);
            again.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        }
        finally
        {
            await DeleteGstDataAsync(_fixture.TenantId);
        }
    }

    [RequiresPostgres]
    public async Task ReconciliationFlow_DeleteGuards_And_UnknownId404()
    {
        var period = "2026-" + Guid.NewGuid().ToString("N")[..4];

        try
        {
            using var client = AuthenticatedClient();

            var unknown = await client.GetAsync($"/api/reconciliations/{Guid.NewGuid()}");
            unknown.StatusCode.Should().Be(HttpStatusCode.NotFound);

            var created = await client.PostAsJsonAsync("/api/reconciliations", new
            {
                reconType = "BANK",
                period,
            });
            created.StatusCode.Should().Be(HttpStatusCode.Created);
            var body = await created.Content.ReadFromJsonAsync<JsonElement>();
            var runId = body.GetProperty("id").GetGuid();

            var matched = await client.PostAsync($"/api/reconciliations/{runId}/mark-matched", null);
            matched.StatusCode.Should().Be(HttpStatusCode.OK);
            var matchedBody = await matched.Content.ReadFromJsonAsync<JsonElement>();
            matchedBody.GetProperty("status").GetString().Should().Be("MATCHED");

            // A MATCHED run is a completed record and is never deleted.
            var deleteMatched = await client.DeleteAsync($"/api/reconciliations/{runId}");
            deleteMatched.StatusCode.Should().Be(HttpStatusCode.Conflict);

            // An OPEN run deletes cleanly.
            var open = await client.PostAsJsonAsync("/api/reconciliations", new
            {
                reconType = "STOCK",
                period,
            });
            open.StatusCode.Should().Be(HttpStatusCode.Created);
            var openBody = await open.Content.ReadFromJsonAsync<JsonElement>();
            var openId = openBody.GetProperty("id").GetGuid();

            var deleted = await client.DeleteAsync($"/api/reconciliations/{openId}");
            deleted.StatusCode.Should().Be(HttpStatusCode.NoContent);
        }
        finally
        {
            await DeleteGstDataAsync(_fixture.TenantId);
        }
    }

    [RequiresPostgres]
    public async Task ListEndpoints_ReturnPagedShape()
    {
        var period = "2026-" + Guid.NewGuid().ToString("N")[..4];

        try
        {
            using var client = AuthenticatedClient();

            var created = await client.PostAsJsonAsync("/api/gst-filings", new
            {
                returnType = "GSTR1",
                period,
            });
            created.StatusCode.Should().Be(HttpStatusCode.Created);

            var listed = await client.GetAsync("/api/gst-filings?page=1&pageSize=20");
            listed.StatusCode.Should().Be(HttpStatusCode.OK);
            var body = await listed.Content.ReadFromJsonAsync<JsonElement>();
            body.GetProperty("total").GetInt32().Should().Be(1);
            body.GetProperty("items").GetArrayLength().Should().Be(1);

            var filtered = await client.GetAsync(
                "/api/gst-filings?returnType=GSTR3B&page=1&pageSize=20");
            filtered.StatusCode.Should().Be(HttpStatusCode.OK);
            var filteredBody = await filtered.Content.ReadFromJsonAsync<JsonElement>();
            filteredBody.GetProperty("total").GetInt32().Should().Be(0);
        }
        finally
        {
            await DeleteGstDataAsync(_fixture.TenantId);
        }
    }

    private HttpClient AuthenticatedClient()
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue(
                "Bearer", CreateAccessToken("gst.read", "gst.write"));
        return client;
    }

    /// <summary>
    /// Mints a platform JWT the way Identity's JwtTokenService does
    /// (HMAC-SHA256, sub + tenant_id + email + repeated perm claims),
    /// signed with the test key the factory configures the Api to
    /// validate. GST never mints tokens in production — this is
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

    private static async Task DeleteGstDataAsync(Guid tenantId)
    {
        var connectionString = Environment.GetEnvironmentVariable("GST_TEST_CONNECTION");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return;
        }

        try
        {
            using var connection = new NpgsqlConnection(connectionString);
            await connection.OpenAsync();

            // GST has no foreign keys inside its schema, so the order
            // does not matter; children-first anyway, for readability.
            string[] tables =
            {
                "gst_filings",
                "e_invoices",
                "e_way_bills",
                "gst_ledger_entries",
                "itc_claims",
                "reconciliations",
                "outbox_events",
                "inbox_events",
            };

            foreach (var table in tables)
            {
                try
                {
                    using var command = new NpgsqlCommand(
                        $"DELETE FROM gst.{table} WHERE tenant_id = @t", connection);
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

    private sealed class GstApiFactory : WebApplicationFactory<Program>
    {
        private readonly TestFixture _fixture;

        public GstApiFactory(TestFixture fixture)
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
                    Environment.GetEnvironmentVariable("GST_TEST_CONNECTION");
                if (!string.IsNullOrWhiteSpace(connectionString))
                {
                    overrides["ConnectionStrings:Gst"] = connectionString;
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
                    ["ConnectionStrings:Gst"] =
                        "Host=127.0.0.1;Port=1;Database=anaya_gst;Username=postgres;Password=<redacted>",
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
