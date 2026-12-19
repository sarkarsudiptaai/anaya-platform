// Dependency: WebApplicationFactory<Program> needs the POS API's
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
using Anaya.Pos.Infrastructure;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.IdentityModel.Tokens;
using Npgsql;
using Xunit;

namespace Anaya.Pos.Tests;

/// <summary>
/// End-to-end HTTP tests for the POS API, running the real application
/// in memory against a real PostgreSQL database. Auth is ENFORCED
/// (blueprint §8: JWT bearer <redacted> a fallback policy requiring an
/// authenticated user on every controller; [AllowAnonymous] only on
/// /health and /health/ready). Tests mint their own platform JWTs with
/// the test signing key — the same key/issuer/audience the Api
/// validates — so no Identity service or Keycloak is needed: POS only
/// validates Identity's tokens, it never logs anyone in.
///
/// The API is pointed at the test database and the fixture tenant by
/// overriding the app's configuration in memory:
///   ConnectionStrings:Pos       = POS_TEST_CONNECTION (only when set)
///   Tenancy:DefaultTenantId     = fixture TenantId
///   Jwt:SigningKey/Issuer/Audience/AccessTokenMinutes/RefreshTokenDays
///     = fixed test values (a signing key of 32+ chars, so startup's
///     fail-fast key check passes without depending on appsettings files).
/// Tokens carry a tenant_id claim equal to the fixture tenant id, so the
/// HttpContextTenantProvider stamps every row with it and the fixture
/// cleanup (plus DeletePosDataAsync below) can remove them. The
/// token's sub claim is a fixed Guid.
///
/// The full-flow test drives the whole POS day over HTTP: open day →
/// sale → line → payment → complete → close day, then the offline queue
/// (enqueue → conflict → resolve), checking the outbox rows at the end.
///
/// VERIFIED endpoint surface (read from Anaya.Pos.Api on 2026-12-04 —
/// controllers declare their own explicit routes):
///   GET  /api/day-sessions, /api/sales, /api/voids,
///        /api/offline-sync, /api/sync-conflicts → 200, body
///        { items, page, pageSize, total } (pos.read)
///   GET  /api/day-sessions/{id}, /api/sales/{id}, /api/voids/{id},
///        /api/offline-sync/{id}, /api/sync-conflicts/{id} → 200
///        (pos.read)
///   GET  /api/sales/{id}/lines, /api/sales/{id}/payments → 200
///        (pos.read)
///   POST /api/day-sessions, /api/sales, /api/offline-sync,
///        /api/sync-conflicts → 201, body is the response DTO
///        (pos.write)
///   POST /api/day-sessions/{id}/close → 200 (pos.write)
///   POST /api/sales/{id}/lines, /api/sales/{id}/payments → 200
///        (pos.write)
///   DELETE /api/sales/{id}/lines/{lineId} → 204 (pos.write)
///   POST /api/sales/{id}/complete, /void, /mark-synced → 200
///        (pos.write)
///   PUT  /api/sale-payments/{id}/status → 200 (pos.write)
///   POST /api/offline-sync/{id}/mark-synced, /mark-failed,
///        /mark-conflict, /retry → 200 (pos.write)
///   POST /api/sync-conflicts/{id}/resolve → 200 (pos.write)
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
public sealed class PosApiTests : IClassFixture<TestFixture>, IDisposable
{
    private const string TestSigningKey = "test-signing-key-that-is-long-enough-0123456789";
    private const string TestIssuer = "anaya-test";
    private const string TestAudience = "anaya-test";

    // Fixed acting user: the token sub claim is the acting user's id.
    private static readonly Guid TestUserId = Guid.Parse("11111111-1111-1111-1111-111111111111");

    private readonly TestFixture _fixture;
    private readonly PosApiFactory _factory;

    public PosApiTests(TestFixture fixture)
    {
        _fixture = fixture;
        _factory = new PosApiFactory(fixture);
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
    public async Task Anonymous_ListSales_Returns401()
    {
        using var client = _factory.CreateClient();

        var response = await client.GetAsync("/api/sales");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Anonymous_ListDaySessions_Returns401()
    {
        using var client = _factory.CreateClient();

        var response = await client.GetAsync("/api/day-sessions");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task ReadOnlyToken_OpenDaySession_Returns403()
    {
        using var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", CreateAccessToken("pos.read"));

        var response = await client.PostAsJsonAsync("/api/day-sessions", new
        {
            storeId = Guid.NewGuid(),
            tillId = Guid.NewGuid(),
            openingCash = 5000m,
        });

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task OpenDaySession_InvalidBody_Returns400()
    {
        using var client = AuthenticatedClient();

        // Opening cash must not be negative — validation fails before any
        // handler touches the database.
        var response = await client.PostAsJsonAsync("/api/day-sessions", new
        {
            storeId = Guid.NewGuid(),
            tillId = Guid.NewGuid(),
            openingCash = -1m,
        });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [RequiresPostgres]
    public async Task GetDaySession_UnknownId_Returns404()
    {
        using var client = AuthenticatedClient();

        try
        {
            var response = await client.GetAsync($"/api/day-sessions/{Guid.NewGuid()}");

            response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        }
        finally
        {
            await DeletePosDataAsync(_fixture.TenantId);
        }
    }

    [RequiresPostgres]
    public async Task GetSale_UnknownId_Returns404()
    {
        using var client = AuthenticatedClient();

        try
        {
            var response = await client.GetAsync($"/api/sales/{Guid.NewGuid()}");

            response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        }
        finally
        {
            await DeletePosDataAsync(_fixture.TenantId);
        }
    }

    [RequiresPostgres]
    public async Task FullFlow_OpenSaleCompleteClose_Returns201s_AndWrongState_Returns400()
    {
        using var client = AuthenticatedClient();
        var storeId = Guid.NewGuid();
        var tillId = Guid.NewGuid();
        var invoiceSuffix = Guid.NewGuid().ToString("N")[..8];

        try
        {
            // Open the day.
            var sessionResponse = await client.PostAsJsonAsync("/api/day-sessions", new
            {
                storeId,
                tillId,
                openingCash = 5000m,
            });
            sessionResponse.StatusCode.Should().Be(HttpStatusCode.Created);
            var session = await sessionResponse.Content.ReadFromJsonAsync<JsonElement>();
            var sessionId = session.GetProperty("id").GetGuid();
            session.GetProperty("status").GetString().Should().Be("OPEN");

            // Wrong-state: a second open session on the same till.
            var secondOpen = await client.PostAsJsonAsync("/api/day-sessions", new
            {
                storeId,
                tillId,
                openingCash = 5000m,
            });
            secondOpen.StatusCode.Should().Be(HttpStatusCode.BadRequest);

            // Sale 1: 330 total, cash 400 authorised — capped at 330 at close.
            var saleResponse = await client.PostAsJsonAsync("/api/sales", new
            {
                invoiceNumber = "INV-" + invoiceSuffix + "-1",
                storeId,
                tillId,
                daySessionId = sessionId,
                customerId = (Guid?)null,
                offlineCreated = false,
                idempotencyKey = "key-" + invoiceSuffix + "-1",
            });
            saleResponse.StatusCode.Should().Be(HttpStatusCode.Created);
            var sale = await saleResponse.Content.ReadFromJsonAsync<JsonElement>();
            var saleId = sale.GetProperty("id").GetGuid();
            sale.GetProperty("status").GetString().Should().Be("DRAFT");

            // Completing a draft with no lines and no payments: 400.
            var completeEmpty = await client.PostAsync($"/api/sales/{saleId}/complete", null);
            completeEmpty.StatusCode.Should().Be(HttpStatusCode.BadRequest);

            var line = await client.PostAsJsonAsync($"/api/sales/{saleId}/lines", new
            {
                skuId = Guid.NewGuid(),
                qty = 1m,
                unitPrice = 330m,
                discount = 0m,
                taxRate = 0m,
                batchId = (Guid?)null,
            });
            line.StatusCode.Should().Be(HttpStatusCode.OK);
            var lineBody = await line.Content.ReadFromJsonAsync<JsonElement>();
            var lineId = lineBody.GetProperty("id").GetGuid();

            // Completing with lines but no payment: 400.
            var completeUnpaid = await client.PostAsync($"/api/sales/{saleId}/complete", null);
            completeUnpaid.StatusCode.Should().Be(HttpStatusCode.BadRequest);

            var payment = await client.PostAsJsonAsync($"/api/sales/{saleId}/payments", new
            {
                method = "CASH",
                amount = 400m,
                reference = (string?)null,
                status = (string?)null,
            });
            payment.StatusCode.Should().Be(HttpStatusCode.OK);
            var paymentBody = await payment.Content.ReadFromJsonAsync<JsonElement>();
            var paymentId = paymentBody.GetProperty("id").GetGuid();
            paymentBody.GetProperty("status").GetString().Should().Be("AUTHORISED");

            var completed = await client.PostAsync($"/api/sales/{saleId}/complete", null);
            completed.StatusCode.Should().Be(HttpStatusCode.OK);
            var completedBody = await completed.Content.ReadFromJsonAsync<JsonElement>();
            completedBody.GetProperty("status").GetString().Should().Be("COMPLETED");
            completedBody.GetProperty("grandTotal").GetDecimal().Should().Be(330m);

            // Completing a COMPLETED sale: 400.
            var completeAgain = await client.PostAsync($"/api/sales/{saleId}/complete", null);
            completeAgain.StatusCode.Should().Be(HttpStatusCode.BadRequest);

            // Sale 2: 100 total, UPI 100 — not cash, not counted at close.
            var sale2Response = await client.PostAsJsonAsync("/api/sales", new
            {
                invoiceNumber = "INV-" + invoiceSuffix + "-2",
                storeId,
                tillId,
                daySessionId = sessionId,
                customerId = (Guid?)null,
                offlineCreated = false,
                idempotencyKey = "key-" + invoiceSuffix + "-2",
            });
            sale2Response.StatusCode.Should().Be(HttpStatusCode.Created);
            var sale2 = await sale2Response.Content.ReadFromJsonAsync<JsonElement>();
            var sale2Id = sale2.GetProperty("id").GetGuid();

            await client.PostAsJsonAsync($"/api/sales/{sale2Id}/lines", new
            {
                skuId = Guid.NewGuid(),
                qty = 1m,
                unitPrice = 100m,
                discount = 0m,
                taxRate = 0m,
                batchId = (Guid?)null,
            });
            await client.PostAsJsonAsync($"/api/sales/{sale2Id}/payments", new
            {
                method = "UPI",
                amount = 100m,
                reference = (string?)null,
                status = (string?)null,
            });
            var completed2 = await client.PostAsync($"/api/sales/{sale2Id}/complete", null);
            completed2.StatusCode.Should().Be(HttpStatusCode.OK);

            // Payment status: CAPTURED then REFUNDED is allowed; a
            // REFUNDED payment stops counting at close (tested in
            // HandlerTests; here the UPI payment stays AUTHORISED).
            var captured = await client.PutAsJsonAsync($"/api/sale-payments/{paymentId}/status", new
            {
                status = "CAPTURED",
            });
            captured.StatusCode.Should().Be(HttpStatusCode.OK);

            // Wrong-state: capture a CAPTURED payment again is fine
            // (AUTHORISED -> CAPTURED only from AUTHORISED — this one is
            // already CAPTURED, so the domain rejects it).
            var captureAgain = await client.PutAsJsonAsync($"/api/sale-payments/{paymentId}/status", new
            {
                status = "CAPTURED",
            });
            captureAgain.StatusCode.Should().Be(HttpStatusCode.BadRequest);

            // Close the day: expected 5000 + 330 (capped) = 5330.
            var closed = await client.PostAsJsonAsync($"/api/day-sessions/{sessionId}/close", new
            {
                closingCash = 5330m,
            });
            closed.StatusCode.Should().Be(HttpStatusCode.OK);
            var closedBody = await closed.Content.ReadFromJsonAsync<JsonElement>();
            closedBody.GetProperty("status").GetString().Should().Be("CLOSED");
            closedBody.GetProperty("expectedCash").GetDecimal().Should().Be(5330m);
            closedBody.GetProperty("variance").GetDecimal().Should().Be(0m);

            // Closing a CLOSED session: 400.
            var closeAgain = await client.PostAsJsonAsync($"/api/day-sessions/{sessionId}/close", new
            {
                closingCash = 5330m,
            });
            closeAgain.StatusCode.Should().Be(HttpStatusCode.BadRequest);

            // The lines list shows the one line; the payments list the one
            // CAPTURED payment.
            var lines = await client.GetAsync($"/api/sales/{saleId}/lines");
            var linesBody = await lines.Content.ReadFromJsonAsync<JsonElement>();
            linesBody.GetProperty("total").GetInt32().Should().Be(1);
            linesBody.GetProperty("items")[0].GetProperty("id").GetGuid().Should().Be(lineId);

            var payments = await client.GetAsync($"/api/sales/{saleId}/payments");
            var paymentsBody = await payments.Content.ReadFromJsonAsync<JsonElement>();
            paymentsBody.GetProperty("total").GetInt32().Should().Be(1);
            paymentsBody.GetProperty("items")[0].GetProperty("status").GetString().Should().Be("CAPTURED");

            // The outbox carries one row per completed piece of work, each
            // with its real aggregate id.
            using var db = _fixture.CreateDbContext();
            var outboxRows = await db.OutboxEvents
                .Where(e => e.TenantId == _fixture.TenantId)
                .ToListAsync();
            outboxRows.Should().Contain(e => e.EventType == "PosDaySessionOpened");
            outboxRows.Should().Contain(e => e.EventType == "PosSaleCompleted");
            outboxRows.Should().Contain(e => e.EventType == "PosDaySessionClosed");
            outboxRows.Should().OnlyContain(e => e.Status == "PENDING");
        }
        finally
        {
            await DeletePosDataAsync(_fixture.TenantId);
        }
    }

    [RequiresPostgres]
    public async Task IdempotencyReplay_ReturnsOriginalSale_AndDuplicateInvoice_Returns409()
    {
        using var client = AuthenticatedClient();
        var storeId = Guid.NewGuid();
        var tillId = Guid.NewGuid();
        var invoiceSuffix = Guid.NewGuid().ToString("N")[..8];

        try
        {
            var sessionResponse = await client.PostAsJsonAsync("/api/day-sessions", new
            {
                storeId,
                tillId,
                openingCash = 5000m,
            });
            var session = await sessionResponse.Content.ReadFromJsonAsync<JsonElement>();
            var sessionId = session.GetProperty("id").GetGuid();

            var first = await client.PostAsJsonAsync("/api/sales", new
            {
                invoiceNumber = "INV-" + invoiceSuffix,
                storeId,
                tillId,
                daySessionId = sessionId,
                customerId = (Guid?)null,
                offlineCreated = false,
                idempotencyKey = "key-" + invoiceSuffix,
            });
            first.StatusCode.Should().Be(HttpStatusCode.Created);
            var firstBody = await first.Content.ReadFromJsonAsync<JsonElement>();
            var firstId = firstBody.GetProperty("id").GetGuid();

            // Same idempotency key, different invoice number: the original
            // sale is returned (200, not 201, and the same id).
            var replay = await client.PostAsJsonAsync("/api/sales", new
            {
                invoiceNumber = "INV-" + invoiceSuffix + "-OTHER",
                storeId,
                tillId,
                daySessionId = sessionId,
                customerId = (Guid?)null,
                offlineCreated = false,
                idempotencyKey = "key-" + invoiceSuffix,
            });
            replay.StatusCode.Should().Be(HttpStatusCode.OK);
            var replayBody = await replay.Content.ReadFromJsonAsync<JsonElement>();
            replayBody.GetProperty("id").GetGuid().Should().Be(firstId);
            replayBody.GetProperty("invoiceNumber").GetString().Should().Be("INV-" + invoiceSuffix);

            // Same invoice number, different idempotency key: 409.
            var duplicate = await client.PostAsJsonAsync("/api/sales", new
            {
                invoiceNumber = "INV-" + invoiceSuffix,
                storeId,
                tillId,
                daySessionId = sessionId,
                customerId = (Guid?)null,
                offlineCreated = false,
                idempotencyKey = "key-" + invoiceSuffix + "-other",
            });
            duplicate.StatusCode.Should().Be(HttpStatusCode.Conflict);
        }
        finally
        {
            await DeletePosDataAsync(_fixture.TenantId);
        }
    }

    [RequiresPostgres]
    public async Task VoidSale_OverHttp_ThenSecondVoid_Returns400()
    {
        using var client = AuthenticatedClient();
        var storeId = Guid.NewGuid();
        var tillId = Guid.NewGuid();
        var invoiceSuffix = Guid.NewGuid().ToString("N")[..8];
        var approvedBy = Guid.NewGuid();

        try
        {
            var sessionResponse = await client.PostAsJsonAsync("/api/day-sessions", new
            {
                storeId,
                tillId,
                openingCash = 5000m,
            });
            var session = await sessionResponse.Content.ReadFromJsonAsync<JsonElement>();
            var sessionId = session.GetProperty("id").GetGuid();

            var saleResponse = await client.PostAsJsonAsync("/api/sales", new
            {
                invoiceNumber = "INV-" + invoiceSuffix,
                storeId,
                tillId,
                daySessionId = sessionId,
                customerId = (Guid?)null,
                offlineCreated = false,
                idempotencyKey = "key-" + invoiceSuffix,
            });
            var sale = await saleResponse.Content.ReadFromJsonAsync<JsonElement>();
            var saleId = sale.GetProperty("id").GetGuid();

            await client.PostAsJsonAsync($"/api/sales/{saleId}/lines", new
            {
                skuId = Guid.NewGuid(),
                qty = 1m,
                unitPrice = 100m,
                discount = 0m,
                taxRate = 0m,
                batchId = (Guid?)null,
            });
            await client.PostAsJsonAsync($"/api/sales/{saleId}/payments", new
            {
                method = "CASH",
                amount = 100m,
                reference = (string?)null,
                status = (string?)null,
            });
            var completed = await client.PostAsync($"/api/sales/{saleId}/complete", null);
            completed.StatusCode.Should().Be(HttpStatusCode.OK);

            // Forged approver GUID in the body is ignored (field no longer
            // exists): without an approver token the void is refused 401.
            var forged = await client.PostAsJsonAsync($"/api/sales/{saleId}/void", new
            {
                reasonCode = "CUSTOMER_LEFT",
                voidedBy = TestUserId,
                approvedBy,
            });
            forged.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

            // Self-approval with own token: 400.
            using var selfRequest = new HttpRequestMessage(HttpMethod.Post,
                $"/api/sales/{saleId}/void")
            {
                Content = JsonContent.Create(new { reasonCode = "CUSTOMER_LEFT" }),
            };
            selfRequest.Headers.Add("X-Approver-Authorization",
                "Bearer " + CreateAccessToken("pos.void.approve", "pos.store.unrestricted"));
            var selfApproved = await client.SendAsync(selfRequest);
            selfApproved.StatusCode.Should().Be(HttpStatusCode.BadRequest);

            // Manager step-up: approver's own token.
            using var voidRequest = new HttpRequestMessage(HttpMethod.Post,
                $"/api/sales/{saleId}/void")
            {
                Content = JsonContent.Create(new { reasonCode = "CUSTOMER_LEFT" }),
            };
            voidRequest.Headers.Add("X-Approver-Authorization",
                "Bearer " + CreateAccessTokenFor(approvedBy,
                    "pos.void.approve", "pos.store.unrestricted"));
            var voided = await client.SendAsync(voidRequest);
            voided.StatusCode.Should().Be(HttpStatusCode.OK);
            var voidedBody = await voided.Content.ReadFromJsonAsync<JsonElement>();
            voidedBody.GetProperty("status").GetString().Should().Be("VOIDED");

            // The void record is listed under /api/voids.
            var voids = await client.GetAsync("/api/voids");
            var voidsBody = await voids.Content.ReadFromJsonAsync<JsonElement>();
            voidsBody.GetProperty("total").GetInt32().Should().Be(1);
            voidsBody.GetProperty("items")[0].GetProperty("saleId").GetGuid().Should().Be(saleId);
            voidsBody.GetProperty("items")[0].GetProperty("approvedBy").GetGuid().Should().Be(approvedBy);

            // Voiding a VOIDED sale: 400.
            using var voidAgainRequest = new HttpRequestMessage(HttpMethod.Post,
                $"/api/sales/{saleId}/void")
            {
                Content = JsonContent.Create(new { reasonCode = "CUSTOMER_LEFT" }),
            };
            voidAgainRequest.Headers.Add("X-Approver-Authorization",
                "Bearer " + CreateAccessTokenFor(approvedBy,
                    "pos.void.approve", "pos.store.unrestricted"));
            var voidAgain = await client.SendAsync(voidAgainRequest);
            voidAgain.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        }
        finally
        {
            await DeletePosDataAsync(_fixture.TenantId);
        }
    }

    [RequiresPostgres]
    public async Task OfflineQueue_Conflict_ThenResolve_ThenRetry_OverHttp()
    {
        using var client = AuthenticatedClient();
        var documentId = Guid.NewGuid();

        try
        {
            var enqueued = await client.PostAsJsonAsync("/api/offline-sync", new
            {
                documentType = "SALE",
                documentId,
                payload = "{\"total\":330}",
            });
            enqueued.StatusCode.Should().Be(HttpStatusCode.Created);
            var entry = await enqueued.Content.ReadFromJsonAsync<JsonElement>();
            var entryId = entry.GetProperty("id").GetGuid();
            entry.GetProperty("status").GetString().Should().Be("QUEUED");

            // A second QUEUED entry for the same document: 409.
            var duplicate = await client.PostAsJsonAsync("/api/offline-sync", new
            {
                documentType = "SALE",
                documentId,
                payload = "{\"total\":330}",
            });
            duplicate.StatusCode.Should().Be(HttpStatusCode.Conflict);

            // Retry a QUEUED entry: 400 (only FAILED/CONFLICT entries).
            var retryQueued = await client.PostAsync($"/api/offline-sync/{entryId}/retry", null);
            retryQueued.StatusCode.Should().Be(HttpStatusCode.BadRequest);

            // Conflict: opens a SyncConflict row.
            var conflicted = await client.PostAsJsonAsync($"/api/offline-sync/{entryId}/mark-conflict", new
            {
                localPayload = "{\"total\":330}",
                serverPayload = "{\"total\":300}",
            });
            conflicted.StatusCode.Should().Be(HttpStatusCode.OK);
            var conflictedBody = await conflicted.Content.ReadFromJsonAsync<JsonElement>();
            conflictedBody.GetProperty("status").GetString().Should().Be("CONFLICT");

            var conflicts = await client.GetAsync("/api/sync-conflicts");
            var conflictsBody = await conflicts.Content.ReadFromJsonAsync<JsonElement>();
            conflictsBody.GetProperty("total").GetInt32().Should().Be(1);
            var conflictId = conflictsBody.GetProperty("items")[0].GetProperty("id").GetGuid();
            conflictsBody.GetProperty("items")[0].GetProperty("status").GetString().Should().Be("OPEN");

            // Retry while the conflict is open: 400.
            var retryBlocked = await client.PostAsync($"/api/offline-sync/{entryId}/retry", null);
            retryBlocked.StatusCode.Should().Be(HttpStatusCode.BadRequest);

            var resolved = await client.PostAsJsonAsync($"/api/sync-conflicts/{conflictId}/resolve", new
            {
                resolution = "SERVER_WINS",
            });
            resolved.StatusCode.Should().Be(HttpStatusCode.OK);
            var resolvedBody = await resolved.Content.ReadFromJsonAsync<JsonElement>();
            resolvedBody.GetProperty("status").GetString().Should().Be("RESOLVED");

            // Now the retry is allowed.
            var retried = await client.PostAsync($"/api/offline-sync/{entryId}/retry", null);
            retried.StatusCode.Should().Be(HttpStatusCode.OK);
            var retriedBody = await retried.Content.ReadFromJsonAsync<JsonElement>();
            retriedBody.GetProperty("status").GetString().Should().Be("QUEUED");

            // Mark synced.
            var synced = await client.PostAsync($"/api/offline-sync/{entryId}/mark-synced", null);
            synced.StatusCode.Should().Be(HttpStatusCode.OK);
            var syncedBody = await synced.Content.ReadFromJsonAsync<JsonElement>();
            syncedBody.GetProperty("status").GetString().Should().Be("SYNCED");

            // The outbox carries the conflict event (the sync-completed
            // event is emitted by MarkSaleSynced, not by the queue).
            using var db = _fixture.CreateDbContext();
            var outboxRows = await db.OutboxEvents
                .Where(e => e.TenantId == _fixture.TenantId)
                .ToListAsync();
            outboxRows.Should().Contain(e => e.EventType == "PosSyncConflictRaised");
            outboxRows.Should().OnlyContain(e => e.Status == "PENDING");
        }
        finally
        {
            await DeletePosDataAsync(_fixture.TenantId);
        }
    }

    // -- helpers ---------------------------------------------------------

    private HttpClient AuthenticatedClient()
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue(
                "Bearer", CreateAccessToken("pos.read", "pos.sell", "pos.day.open", "pos.day.close",
                "pos.void", "pos.sync.write", "pos.sync.resolve", "pos.audit.read",
                "pos.store.unrestricted"));
        return client;
    }

    /// <summary>
    /// Mints a platform JWT the way Identity's JwtTokenService does
    /// (HMAC-SHA256, sub + tenant_id + email + repeated perm claims),
    /// signed with the test key the factory configures the Api to
    /// validate. POS never mints tokens in production — this is
    /// test-only, mirroring the token Identity issues. The sub claim is
    /// the fixed TestUserId so attribution is deterministic.
    /// </summary>
    private string CreateAccessToken(params string[] permissions) =>
        CreateAccessTokenFor(TestUserId, permissions);

    private string CreateAccessTokenFor(Guid userId, params string[] permissions)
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
        var token = new JwtSecurityToken(
            issuer: TestIssuer,
            audience: TestAudience,
            claims: claims,
            notBefore: now,
            expires: now.AddMinutes(15),
            signingCredentials: credentials);
        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    private static async Task DeletePosDataAsync(Guid tenantId)
    {
        var connectionString = Environment.GetEnvironmentVariable("POS_TEST_CONNECTION");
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
                "sale_lines",
                "sale_payments",
                "voids",
                "sales",
                "day_sessions",
                "offline_sync_queue",
                "sync_conflicts",
                "pos_audit_log",
                "outbox_events",
                "inbox_events",
            };

            foreach (var table in tables)
            {
                try
                {
                    using var command = new NpgsqlCommand(
                        $"DELETE FROM pos.{table} WHERE tenant_id = @t", connection);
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

    private sealed class PosApiFactory : WebApplicationFactory<Program>
    {
        private readonly TestFixture _fixture;

        public PosApiFactory(TestFixture fixture)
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
                    Environment.GetEnvironmentVariable("POS_TEST_CONNECTION");
                if (!string.IsNullOrWhiteSpace(connectionString))
                {
                    overrides["ConnectionStrings:Pos"] = connectionString;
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
                    ["ConnectionStrings:Pos"] =
                        "Host=127.0.0.1;Port=1;Database=anaya_pos;Username=postgres;Password=<redacted>",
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
