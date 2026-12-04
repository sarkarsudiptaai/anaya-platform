// Dependency: WebApplicationFactory<Program> needs the Exceptions API's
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
using Anaya.Exceptions.Infrastructure;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.IdentityModel.Tokens;
using Npgsql;
using Xunit;

namespace Anaya.Exceptions.Tests;

/// <summary>
/// End-to-end HTTP tests for the Exceptions API, running the real application
/// in memory against a real PostgreSQL database. Auth is ENFORCED
/// (blueprint §8: JWT bearer <redacted> a fallback policy requiring an
/// authenticated user on every controller; [AllowAnonymous] only on
/// /health and /health/ready). Tests mint their own platform JWTs with
/// the test signing key — the same key/issuer/audience the Api
/// validates — so no Identity service or Keycloak is needed: Exceptions
/// only validates Identity's tokens, it never logs anyone in.
///
/// The API is pointed at the test database and the fixture tenant by
/// overriding the app's configuration in memory:
///   ConnectionStrings:Exceptions = EXCEPTIONS_TEST_CONNECTION (only when set)
///   Tenancy:DefaultTenantId      = fixture TenantId
///   Jwt:SigningKey/Issuer/Audience/AccessTokenMinutes/RefreshTokenDays
///     = fixed test values (a signing key of 32+ chars, so startup's
///     fail-fast key check passes without depending on appsettings files).
/// Tokens carry a tenant_id claim equal to the fixture tenant id, so the
/// HttpContextTenantProvider stamps every row with it and the fixture
/// cleanup (plus DeleteExceptionsDataAsync below) can remove them. The
/// token's sub claim is a fixed Guid.
///
/// The full-flow test drives the whole Exceptions lifecycle over HTTP:
/// anomaly → start-investigation → resolve → case → assign → note →
/// recommendation → approve (approver is the token's sub claim) →
/// mark-executed → audit record, checking the outbox rows at the end.
/// Separate tests drive the anomaly flow (dismiss from OPEN, resolve
/// after dismiss refused), the case flow (duplicate number 409, update,
/// delete guards, close from OPEN refused), the recommendation flow
/// (reject with reason, approve after reject refused, mark-executed from
/// PENDING refused), the case-notes flow (note on a missing case 404,
/// note on a CLOSED case refused), the audit flow (record, list by
/// actor), the unknown-id 404s and the paged list shape.
///
/// VERIFIED endpoint surface (read from Anaya.Exceptions.Api on 2026-12-04 —
/// controllers declare their own explicit routes):
///   GET  /api/anomaly-events → 200, body { items, page, pageSize, total }
///        (exceptions.read)
///   GET  /api/anomaly-events/{id} → 200 (exceptions.read)
///   POST /api/anomaly-events → 201, body is the response DTO (exceptions.write)
///   POST /api/anomaly-events/{id}/start-investigation → 200 (exceptions.write)
///   POST /api/anomaly-events/{id}/resolve → 200 (exceptions.write)
///   POST /api/anomaly-events/{id}/dismiss → 200 (exceptions.write)
///   GET  /api/exception-cases → 200 (exceptions.read)
///   GET  /api/exception-cases/{id} → 200 (exceptions.read)
///   GET  /api/exception-cases/{id}/notes → 200 (exceptions.read)
///   POST /api/exception-cases → 201 (exceptions.write)
///   PUT  /api/exception-cases/{id} → 200 (exceptions.write)
///   POST /api/exception-cases/{id}/assign → 200 (exceptions.write)
///   POST /api/exception-cases/{id}/start-investigation → 200 (exceptions.write)
///   POST /api/exception-cases/{id}/resolve → 200 (exceptions.write)
///   POST /api/exception-cases/{id}/close → 200 (exceptions.write)
///   DELETE /api/exception-cases/{id} → 204 (exceptions.write)
///   GET  /api/case-notes/{id} → 200 (exceptions.read)
///   POST /api/case-notes → 201 (exceptions.write; body { caseId, note } —
///        the author is the authenticated user, never the body)
///   GET  /api/ai-recommendations → 200 (exceptions.read)
///   GET  /api/ai-recommendations/{id} → 200 (exceptions.read)
///   POST /api/ai-recommendations → 201 (exceptions.write)
///   POST /api/ai-recommendations/{id}/approve → 200 (exceptions.write;
///        approver is the authenticated user, body { reason } is optional)
///   POST /api/ai-recommendations/{id}/reject → 200 (exceptions.write)
///   POST /api/ai-recommendations/{id}/mark-executed → 200 (exceptions.write)
///   GET  /api/ai-approvals → 200 (exceptions.read)
///   GET  /api/ai-approvals/{id} → 200 (exceptions.read)
///   GET  /api/audit-events → 200 (exceptions.read)
///   GET  /api/audit-events/{id} → 200 (exceptions.read)
///   POST /api/audit-events → 201 (exceptions.write)
///   Status mapping: validation → 400, not_found → 404, conflict → 409,
///   missing/invalid token → 401, authenticated but lacking the
///   permission → 403.
///   Request bodies are the *Request records, camelCase JSON, exactly as
///   the exit-check Swagger flow sends them. Case number is unique per
///   tenant, so every test uses fresh values per run.
/// Tests that touch data need PostgreSQL — see
/// <see cref="RequiresPostgresAttribute"/> and tests/README.md. The health
/// and anonymous/forbidden tests need no database: auth runs before any
/// handler touches it.
/// </summary>
public sealed class ExceptionsApiTests : IClassFixture<TestFixture>, IDisposable
{
    private const string TestSigningKey = "test-signing-key-that-is-long-enough-0123456789";
    private const string TestIssuer = "anaya-test";
    private const string TestAudience = "anaya-test";

    // Fixed acting user: the token sub claim is the acting user's id.
    private static readonly Guid TestUserId = Guid.Parse("11111111-1111-1111-1111-111111111111");

    private readonly TestFixture _fixture;
    private readonly ExceptionsApiFactory _factory;

    public ExceptionsApiTests(TestFixture fixture)
    {
        _fixture = fixture;
        _factory = new ExceptionsApiFactory(fixture);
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
    public async Task Anonymous_ListAnomalyEvents_Returns401()
    {
        using var client = _factory.CreateClient();

        var response = await client.GetAsync("/api/anomaly-events");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Anonymous_GetExceptionCase_Returns401()
    {
        using var client = _factory.CreateClient();

        var response = await client.GetAsync($"/api/exception-cases/{Guid.NewGuid()}");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task ReadOnlyToken_CreateAnomalyEvent_Returns403()
    {
        using var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", CreateAccessToken("exceptions.read"));

        var response = await client.PostAsJsonAsync("/api/anomaly-events", new
        {
            ruleCode = "A01",
            entityType = "POS_SALE",
            entityId = Guid.NewGuid(),
            severity = (string?)null,
            payload = (string?)null,
        });

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task CreateAnomalyEvent_InvalidBody_Returns400()
    {
        using var client = AuthenticatedClient();

        var response = await client.PostAsJsonAsync("/api/anomaly-events", new
        {
            ruleCode = "",
            entityType = "POS_SALE",
            entityId = Guid.NewGuid(),
            severity = (string?)null,
            payload = (string?)null,
        });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [RequiresPostgres]
    public async Task FullFlow_Anomaly_Case_Note_Recommendation_Approve_Execute_Audit_OverHttp()
    {
        using var client = AuthenticatedClient();
        var entityId = Guid.NewGuid();
        var caseNumber = "CASE-" + Guid.NewGuid().ToString("N")[..8];

        try
        {
            var anomalyId = await CreateAnomalyAsync(client, "A03", entityId, "HIGH");

            var investigated = await client.PostAsync(
                $"/api/anomaly-events/{anomalyId}/start-investigation", null);
            investigated.StatusCode.Should().Be(HttpStatusCode.OK);
            var investigatedBody = await investigated.Content.ReadFromJsonAsync<JsonElement>();
            investigatedBody.GetProperty("status").GetString().Should().Be("INVESTIGATING");

            var resolved = await client.PostAsync(
                $"/api/anomaly-events/{anomalyId}/resolve", null);
            resolved.StatusCode.Should().Be(HttpStatusCode.OK);
            var resolvedBody = await resolved.Content.ReadFromJsonAsync<JsonElement>();
            resolvedBody.GetProperty("status").GetString().Should().Be("RESOLVED");

            var createdCase = await client.PostAsJsonAsync("/api/exception-cases", new
            {
                caseNumber,
                sourceType = "ANOMALY",
                sourceId = anomalyId,
                title = "Refund fraud suspected",
                assignedTo = (Guid?)null,
            });
            createdCase.StatusCode.Should().Be(HttpStatusCode.Created);
            var caseBody = await createdCase.Content.ReadFromJsonAsync<JsonElement>();
            var caseId = caseBody.GetProperty("id").GetGuid();
            caseBody.GetProperty("status").GetString().Should().Be("OPEN");

            var assigned = await client.PostAsJsonAsync(
                $"/api/exception-cases/{caseId}/assign", new
                {
                    assignedTo = TestUserId,
                });
            assigned.StatusCode.Should().Be(HttpStatusCode.OK);
            var assignedBody = await assigned.Content.ReadFromJsonAsync<JsonElement>();
            assignedBody.GetProperty("assignedTo").GetGuid().Should().Be(TestUserId);

            var noted = await client.PostAsJsonAsync("/api/case-notes", new
            {
                caseId,
                note = "Checked the till tape.",
            });
            noted.StatusCode.Should().Be(HttpStatusCode.Created);
            var notedBody = await noted.Content.ReadFromJsonAsync<JsonElement>();
            notedBody.GetProperty("author").GetGuid().Should().Be(TestUserId);

            var notes = await client.GetAsync($"/api/exception-cases/{caseId}/notes");
            var notesBody = await notes.Content.ReadFromJsonAsync<JsonElement>();
            notesBody.GetProperty("total").GetInt32().Should().Be(1);

            var createdRecommendation = await client.PostAsJsonAsync("/api/ai-recommendations", new
            {
                recommendationType = "PRICE",
                entityId,
                payload = "{\"sku\":\"X\",\"price\":95}",
                confidence = 87.5m,
            });
            createdRecommendation.StatusCode.Should().Be(HttpStatusCode.Created);
            var recommendationBody = await createdRecommendation.Content.ReadFromJsonAsync<JsonElement>();
            var recommendationId = recommendationBody.GetProperty("id").GetGuid();
            recommendationBody.GetProperty("status").GetString().Should().Be("PENDING");

            var approved = await client.PostAsJsonAsync(
                $"/api/ai-recommendations/{recommendationId}/approve", new
                {
                    reason = "Margin checked.",
                });
            approved.StatusCode.Should().Be(HttpStatusCode.OK);
            var approvedBody = await approved.Content.ReadFromJsonAsync<JsonElement>();
            approvedBody.GetProperty("status").GetString().Should().Be("APPROVED");

            var approvals = await client.GetAsync(
                $"/api/ai-approvals?recommendationId={recommendationId}");
            var approvalsBody = await approvals.Content.ReadFromJsonAsync<JsonElement>();
            approvalsBody.GetProperty("total").GetInt32().Should().Be(1);
            approvalsBody.GetProperty("items")[0].GetProperty("approver").GetGuid()
                .Should().Be(TestUserId);
            approvalsBody.GetProperty("items")[0].GetProperty("decision").GetString()
                .Should().Be("APPROVED");

            var executed = await client.PostAsync(
                $"/api/ai-recommendations/{recommendationId}/mark-executed", null);
            executed.StatusCode.Should().Be(HttpStatusCode.OK);
            var executedBody = await executed.Content.ReadFromJsonAsync<JsonElement>();
            executedBody.GetProperty("status").GetString().Should().Be("EXECUTED");

            var audited = await client.PostAsJsonAsync("/api/audit-events", new
            {
                actorId = TestUserId,
                action = "CASE_CLOSED",
                entityType = "ExceptionCase",
                entityId = caseId,
                beforePayload = (string?)null,
                afterPayload = (string?)null,
            });
            audited.StatusCode.Should().Be(HttpStatusCode.Created);

            using var db = _fixture.CreateDbContext();
            var outboxRows = await db.OutboxEvents
                .Where(e => e.TenantId == _fixture.TenantId)
                .ToListAsync();
            outboxRows.Should().Contain(e => e.EventType == "AnomalyDetected");
            outboxRows.Should().Contain(e => e.EventType == "AnomalyResolved");
            outboxRows.Should().Contain(e => e.EventType == "ExceptionCaseOpened");
            outboxRows.Should().Contain(e => e.EventType == "ExceptionCaseAssigned");
            outboxRows.Should().Contain(e => e.EventType == "CaseNoteAdded");
            outboxRows.Should().Contain(e => e.EventType == "AiRecommendationMade");
            outboxRows.Should().Contain(e => e.EventType == "AiRecommendationApproved");
            outboxRows.Should().Contain(e => e.EventType == "AiRecommendationExecuted");
            outboxRows.Should().OnlyContain(e => e.Status == "PENDING");
        }
        finally
        {
            await DeleteExceptionsDataAsync(_fixture.TenantId);
        }
    }

    [RequiresPostgres]
    public async Task AnomalyFlow_DismissFromOpen_ResolveAfterDismiss_Returns400()
    {
        using var client = AuthenticatedClient();

        try
        {
            var anomalyId = await CreateAnomalyAsync(client, "A02", Guid.NewGuid(), "LOW");

            var dismissed = await client.PostAsync(
                $"/api/anomaly-events/{anomalyId}/dismiss", null);
            dismissed.StatusCode.Should().Be(HttpStatusCode.OK);
            var dismissedBody = await dismissed.Content.ReadFromJsonAsync<JsonElement>();
            dismissedBody.GetProperty("status").GetString().Should().Be("DISMISSED");

            var resolved = await client.PostAsync(
                $"/api/anomaly-events/{anomalyId}/resolve", null);
            resolved.StatusCode.Should().Be(HttpStatusCode.BadRequest);

            var investigated = await client.PostAsync(
                $"/api/anomaly-events/{anomalyId}/start-investigation", null);
            investigated.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        }
        finally
        {
            await DeleteExceptionsDataAsync(_fixture.TenantId);
        }
    }

    [RequiresPostgres]
    public async Task CaseFlow_DuplicateNumber_Update_DeleteGuards_CloseGuards_OverHttp()
    {
        using var client = AuthenticatedClient();
        var caseNumber = "CASE-" + Guid.NewGuid().ToString("N")[..8];

        try
        {
            var created = await client.PostAsJsonAsync("/api/exception-cases", new
            {
                caseNumber,
                sourceType = "FAILURE",
                sourceId = Guid.NewGuid(),
                title = "Payment gateway down",
                assignedTo = (Guid?)null,
            });
            created.StatusCode.Should().Be(HttpStatusCode.Created);
            var createdBody = await created.Content.ReadFromJsonAsync<JsonElement>();
            var caseId = createdBody.GetProperty("id").GetGuid();

            var duplicate = await client.PostAsJsonAsync("/api/exception-cases", new
            {
                caseNumber,
                sourceType = "FAILURE",
                sourceId = Guid.NewGuid(),
                title = "Another title",
                assignedTo = (Guid?)null,
            });
            duplicate.StatusCode.Should().Be(HttpStatusCode.Conflict);

            var closeEarly = await client.PostAsync(
                $"/api/exception-cases/{caseId}/close", null);
            closeEarly.StatusCode.Should().Be(HttpStatusCode.BadRequest);

            var updated = await client.PutAsJsonAsync($"/api/exception-cases/{caseId}", new
            {
                title = "Payment gateway down — retried",
            });
            updated.StatusCode.Should().Be(HttpStatusCode.OK);
            var updatedBody = await updated.Content.ReadFromJsonAsync<JsonElement>();
            updatedBody.GetProperty("title").GetString().Should().Be("Payment gateway down — retried");

            var investigated = await client.PostAsync(
                $"/api/exception-cases/{caseId}/start-investigation", null);
            investigated.StatusCode.Should().Be(HttpStatusCode.OK);

            var deleteWorked = await client.DeleteAsync($"/api/exception-cases/{caseId}");
            deleteWorked.StatusCode.Should().Be(HttpStatusCode.Conflict);

            var resolved = await client.PostAsync(
                $"/api/exception-cases/{caseId}/resolve", null);
            resolved.StatusCode.Should().Be(HttpStatusCode.OK);

            var updateResolved = await client.PutAsJsonAsync($"/api/exception-cases/{caseId}", new
            {
                title = "Too late",
            });
            updateResolved.StatusCode.Should().Be(HttpStatusCode.BadRequest);

            var closed = await client.PostAsync(
                $"/api/exception-cases/{caseId}/close", null);
            closed.StatusCode.Should().Be(HttpStatusCode.OK);
            var closedBody = await closed.Content.ReadFromJsonAsync<JsonElement>();
            closedBody.GetProperty("status").GetString().Should().Be("CLOSED");
            closedBody.GetProperty("closedAt").ValueKind.Should().NotBe(JsonValueKind.Null);
        }
        finally
        {
            await DeleteExceptionsDataAsync(_fixture.TenantId);
        }
    }

    [RequiresPostgres]
    public async Task RecommendationFlow_Reject_ApproveAfterReject_MarkExecutedFromPending_OverHttp()
    {
        using var client = AuthenticatedClient();
        var entityId = Guid.NewGuid();

        try
        {
            var created = await client.PostAsJsonAsync("/api/ai-recommendations", new
            {
                recommendationType = "STOCK",
                entityId,
                payload = "{\"sku\":\"X\",\"qty\":10}",
                confidence = (decimal?)null,
            });
            created.StatusCode.Should().Be(HttpStatusCode.Created);
            var createdBody = await created.Content.ReadFromJsonAsync<JsonElement>();
            var recommendationId = createdBody.GetProperty("id").GetGuid();

            var executedEarly = await client.PostAsync(
                $"/api/ai-recommendations/{recommendationId}/mark-executed", null);
            executedEarly.StatusCode.Should().Be(HttpStatusCode.BadRequest);

            var rejected = await client.PostAsJsonAsync(
                $"/api/ai-recommendations/{recommendationId}/reject", new
                {
                    reason = "Too risky.",
                });
            rejected.StatusCode.Should().Be(HttpStatusCode.OK);
            var rejectedBody = await rejected.Content.ReadFromJsonAsync<JsonElement>();
            rejectedBody.GetProperty("status").GetString().Should().Be("REJECTED");

            var approvals = await client.GetAsync(
                $"/api/ai-approvals?recommendationId={recommendationId}&decision=REJECTED");
            var approvalsBody = await approvals.Content.ReadFromJsonAsync<JsonElement>();
            approvalsBody.GetProperty("total").GetInt32().Should().Be(1);
            approvalsBody.GetProperty("items")[0].GetProperty("reason").GetString()
                .Should().Be("Too risky.");

            var approveAfterReject = await client.PostAsJsonAsync(
                $"/api/ai-recommendations/{recommendationId}/approve", new
                {
                    reason = (string?)null,
                });
            approveAfterReject.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        }
        finally
        {
            await DeleteExceptionsDataAsync(_fixture.TenantId);
        }
    }

    [RequiresPostgres]
    public async Task CaseNotesFlow_NoteOnMissingCase_AndNoteOnClosedCase_OverHttp()
    {
        using var client = AuthenticatedClient();

        try
        {
            var missing = await client.PostAsJsonAsync("/api/case-notes", new
            {
                caseId = Guid.NewGuid(),
                note = "No such case.",
            });
            missing.StatusCode.Should().Be(HttpStatusCode.NotFound);

            var created = await client.PostAsJsonAsync("/api/exception-cases", new
            {
                caseNumber = "CASE-" + Guid.NewGuid().ToString("N")[..8],
                sourceType = "FAILURE",
                sourceId = Guid.NewGuid(),
                title = "Closing fast",
                assignedTo = (Guid?)null,
            });
            created.StatusCode.Should().Be(HttpStatusCode.Created);
            var createdBody = await created.Content.ReadFromJsonAsync<JsonElement>();
            var caseId = createdBody.GetProperty("id").GetGuid();

            var resolved = await client.PostAsync(
                $"/api/exception-cases/{caseId}/resolve", null);
            resolved.StatusCode.Should().Be(HttpStatusCode.OK);
            var closed = await client.PostAsync(
                $"/api/exception-cases/{caseId}/close", null);
            closed.StatusCode.Should().Be(HttpStatusCode.OK);

            var late = await client.PostAsJsonAsync("/api/case-notes", new
            {
                caseId,
                note = "Too late.",
            });
            late.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        }
        finally
        {
            await DeleteExceptionsDataAsync(_fixture.TenantId);
        }
    }

    [RequiresPostgres]
    public async Task AuditFlow_Record_AndListByActor_OverHttp()
    {
        using var client = AuthenticatedClient();
        var entityId = Guid.NewGuid();

        try
        {
            var recorded = await client.PostAsJsonAsync("/api/audit-events", new
            {
                actorId = TestUserId,
                action = "CASE_OPENED",
                entityType = "ExceptionCase",
                entityId,
                beforePayload = (string?)null,
                afterPayload = "{\"status\":\"OPEN\"}",
            });
            recorded.StatusCode.Should().Be(HttpStatusCode.Created);
            var recordedBody = await recorded.Content.ReadFromJsonAsync<JsonElement>();
            var auditId = recordedBody.GetProperty("id").GetGuid();

            var fetched = await client.GetAsync($"/api/audit-events/{auditId}");
            fetched.StatusCode.Should().Be(HttpStatusCode.OK);

            var listed = await client.GetAsync($"/api/audit-events?actorId={TestUserId}");
            var listedBody = await listed.Content.ReadFromJsonAsync<JsonElement>();
            listedBody.GetProperty("total").GetInt32().Should().Be(1);

            var otherActor = await client.GetAsync($"/api/audit-events?actorId={Guid.NewGuid()}");
            var otherBody = await otherActor.Content.ReadFromJsonAsync<JsonElement>();
            otherBody.GetProperty("total").GetInt32().Should().Be(0);
        }
        finally
        {
            await DeleteExceptionsDataAsync(_fixture.TenantId);
        }
    }

    [RequiresPostgres]
    public async Task ListEndpoints_Return200_WithPagedShape()
    {
        using var client = AuthenticatedClient();

        try
        {
            await CreateAnomalyAsync(client, "A01", Guid.NewGuid(), null);

            var listed = await client.GetAsync("/api/anomaly-events?page=1&pageSize=20");
            listed.StatusCode.Should().Be(HttpStatusCode.OK);
            var body = await listed.Content.ReadFromJsonAsync<JsonElement>();
            body.GetProperty("total").GetInt32().Should().Be(1);
            body.GetProperty("items").GetArrayLength().Should().Be(1);

            var filtered = await client.GetAsync(
                "/api/anomaly-events?ruleCode=A09&page=1&pageSize=20");
            filtered.StatusCode.Should().Be(HttpStatusCode.OK);
            var filteredBody = await filtered.Content.ReadFromJsonAsync<JsonElement>();
            filteredBody.GetProperty("total").GetInt32().Should().Be(0);

            var cases = await client.GetAsync("/api/exception-cases?page=1&pageSize=20");
            cases.StatusCode.Should().Be(HttpStatusCode.OK);
            var casesBody = await cases.Content.ReadFromJsonAsync<JsonElement>();
            casesBody.GetProperty("total").GetInt32().Should().Be(0);

            var recommendations = await client.GetAsync("/api/ai-recommendations?page=1&pageSize=20");
            recommendations.StatusCode.Should().Be(HttpStatusCode.OK);

            var approvals = await client.GetAsync("/api/ai-approvals?page=1&pageSize=20");
            approvals.StatusCode.Should().Be(HttpStatusCode.OK);

            var audit = await client.GetAsync("/api/audit-events?page=1&pageSize=20");
            audit.StatusCode.Should().Be(HttpStatusCode.OK);
        }
        finally
        {
            await DeleteExceptionsDataAsync(_fixture.TenantId);
        }
    }

    [RequiresPostgres]
    public async Task GetUnknownIds_Return404()
    {
        using var client = AuthenticatedClient();

        var anomaly = await client.GetAsync($"/api/anomaly-events/{Guid.NewGuid()}");
        anomaly.StatusCode.Should().Be(HttpStatusCode.NotFound);

        var exceptionCase = await client.GetAsync($"/api/exception-cases/{Guid.NewGuid()}");
        exceptionCase.StatusCode.Should().Be(HttpStatusCode.NotFound);

        var note = await client.GetAsync($"/api/case-notes/{Guid.NewGuid()}");
        note.StatusCode.Should().Be(HttpStatusCode.NotFound);

        var recommendation = await client.GetAsync($"/api/ai-recommendations/{Guid.NewGuid()}");
        recommendation.StatusCode.Should().Be(HttpStatusCode.NotFound);

        var approval = await client.GetAsync($"/api/ai-approvals/{Guid.NewGuid()}");
        approval.StatusCode.Should().Be(HttpStatusCode.NotFound);

        var audit = await client.GetAsync($"/api/audit-events/{Guid.NewGuid()}");
        audit.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    // -- helpers ---------------------------------------------------------

    private async Task<Guid> CreateAnomalyAsync(HttpClient client, string ruleCode,
        Guid entityId, string? severity)
    {
        var created = await client.PostAsJsonAsync("/api/anomaly-events", new
        {
            ruleCode,
            entityType = "POS_SALE",
            entityId,
            severity,
            payload = "{\"saleId\":\"S-1\"}",
        });
        created.StatusCode.Should().Be(HttpStatusCode.Created);
        var body = await created.Content.ReadFromJsonAsync<JsonElement>();
        body.GetProperty("status").GetString().Should().Be("OPEN");
        return body.GetProperty("id").GetGuid();
    }

    private HttpClient AuthenticatedClient()
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue(
                "Bearer", CreateAccessToken("exceptions.read", "exceptions.write"));
        return client;
    }

    /// <summary>
    /// Mints a platform JWT the way Identity's JwtTokenService does
    /// (HMAC-SHA256, sub + tenant_id + email + repeated perm claims),
    /// signed with the test key the factory configures the Api to
    /// validate. Exceptions never mints tokens in production — this is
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

    private static async Task DeleteExceptionsDataAsync(Guid tenantId)
    {
        var connectionString = Environment.GetEnvironmentVariable("EXCEPTIONS_TEST_CONNECTION");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return;
        }

        try
        {
            using var connection = new NpgsqlConnection(connectionString);
            await connection.OpenAsync();

            // Approvals and notes first: the FKs to recommendations and
            // cases are Restrict.
            string[] tables =
            {
                "ai_approvals",
                "case_notes",
                "ai_recommendations",
                "exception_cases",
                "anomaly_events",
                "audit_events",
                "outbox_events",
                "inbox_events",
            };

            foreach (var table in tables)
            {
                try
                {
                    using var command = new NpgsqlCommand(
                        $"DELETE FROM exceptions.{table} WHERE tenant_id = @t", connection);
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

    private sealed class ExceptionsApiFactory : WebApplicationFactory<Program>
    {
        private readonly TestFixture _fixture;

        public ExceptionsApiFactory(TestFixture fixture)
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
                    Environment.GetEnvironmentVariable("EXCEPTIONS_TEST_CONNECTION");
                if (!string.IsNullOrWhiteSpace(connectionString))
                {
                    overrides["ConnectionStrings:Exceptions"] = connectionString;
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
                    ["ConnectionStrings:Exceptions"] =
                        "Host=127.0.0.1;Port=1;Database=anaya_exceptions;Username=postgres;Password=<redacted>",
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
