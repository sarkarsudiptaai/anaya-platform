// Dependency: WebApplicationFactory<Program> needs the Planning API's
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
using Anaya.Planning.Infrastructure;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.IdentityModel.Tokens;
using Npgsql;
using Xunit;

namespace Anaya.Planning.Tests;

/// <summary>
/// End-to-end HTTP tests for the Planning API, running the real application
/// in memory against a real PostgreSQL database. Auth is ENFORCED
/// (blueprint §8: JWT bearer <redacted> a fallback policy requiring an
/// authenticated user on every controller; [AllowAnonymous] only on
/// /health and /health/ready). Tests mint their own platform JWTs with
/// the test signing key — the same key/issuer/audience the Api
/// validates — so no Identity service or Keycloak is needed: Planning only
/// validates Identity's tokens, it never logs anyone in.
///
/// The API is pointed at the test database and the fixture tenant by
/// overriding the app's configuration in memory:
///   ConnectionStrings:Planning   = PLANNING_TEST_CONNECTION (only when set)
///   Tenancy:DefaultTenantId      = fixture TenantId
///   Jwt:SigningKey/Issuer/Audience/AccessTokenMinutes/RefreshTokenDays
///     = fixed test values (a signing key of 32+ chars, so startup's
///     fail-fast key check passes without depending on appsettings files).
/// Tokens carry a tenant_id claim equal to the fixture tenant id, so the
/// HttpContextTenantProvider stamps every row with it and the fixture
/// cleanup (plus DeletePlanningDataAsync below) can remove them. The
/// token's sub claim is a fixed Guid.
///
/// The full-flow test drives the whole Planning lifecycle over HTTP:
/// plan → approve → forecast → record actual → evaluate → suggestion →
/// approve (ApprovedBy is the token's sub claim) → mark-ordered → OTB
/// budget → record spending → assortment → delist → relist, checking the
/// outbox rows at the end. Separate tests drive the plan flow (update,
/// approve, delete guards on an APPROVED plan), the forecast flow
/// (duplicate 409, update, evaluated guards), the suggestion flow
/// (approve, reject, mark-ordered, delete guards), the assortment flow
/// (duplicate 409, delist/relist, delete guards), the OTB flow (update,
/// record spending past the budget, delete guards), the unknown-id 404s
/// and the paged list shape.
///
/// VERIFIED endpoint surface (read from Anaya.Planning.Api on 2026-12-04 —
/// controllers declare their own explicit routes):
///   GET  /api/plans → 200, body { items, page, pageSize, total }
///        (planning.read)
///   GET  /api/plans/{id} → 200 (planning.read)
///   POST /api/plans → 201, body is the response DTO (planning.write)
///   PUT  /api/plans/{id} → 200 (planning.write)
///   POST /api/plans/{id}/approve → 200 (planning.write)
///   DELETE /api/plans/{id} → 204 (planning.write)
///   GET  /api/forecasts → 200 (planning.read)
///   GET  /api/forecasts/{id} → 200 (planning.read)
///   POST /api/forecasts → 201 (planning.write)
///   PUT  /api/forecasts/{id} → 200 (planning.write)
///   POST /api/forecasts/{id}/record-actual → 200 (planning.write)
///   DELETE /api/forecasts/{id} → 204 (planning.write)
///   GET  /api/forecast-evaluations → 200 (planning.read)
///   GET  /api/forecast-evaluations/{id} → 200 (planning.read)
///   POST /api/forecast-evaluations → 201 (planning.write)
///   GET  /api/replenishment-suggestions → 200 (planning.read)
///   GET  /api/replenishment-suggestions/{id} → 200 (planning.read)
///   POST /api/replenishment-suggestions → 201 (planning.write)
///   POST /api/replenishment-suggestions/{id}/approve → 200 (planning.write)
///   POST /api/replenishment-suggestions/{id}/reject → 200 (planning.write)
///   POST /api/replenishment-suggestions/{id}/mark-ordered → 200 (planning.write)
///   DELETE /api/replenishment-suggestions/{id} → 204 (planning.write)
///   GET  /api/assortments → 200 (planning.read)
///   GET  /api/assortments/{id} → 200 (planning.read)
///   POST /api/assortments → 201 (planning.write)
///   PUT  /api/assortments/{id} → 200 (planning.write)
///   POST /api/assortments/{id}/delist → 200 (planning.write)
///   POST /api/assortments/{id}/relist → 200 (planning.write)
///   DELETE /api/assortments/{id} → 204 (planning.write)
///   GET  /api/otb-budgets → 200 (planning.read)
///   GET  /api/otb-budgets/{id} → 200 (planning.read)
///   POST /api/otb-budgets → 201 (planning.write)
///   PUT  /api/otb-budgets/{id} → 200 (planning.write)
///   POST /api/otb-budgets/{id}/record-spending → 200 (planning.write)
///   DELETE /api/otb-budgets/{id} → 204 (planning.write)
///   Status mapping: validation → 400, not_found → 404, conflict → 409,
///   missing/invalid token → 401, authenticated but lacking the
///   permission → 403.
///   Request bodies are the *Request records, camelCase JSON, exactly as
///   the exit-check Swagger flow sends them. Forecast (SKU, store,
///   period) and assortment (store, SKU) are unique per tenant, so every
///   test uses fresh values per run.
/// Tests that touch data need PostgreSQL — see
/// <see cref="RequiresPostgresAttribute"/> and tests/README.md. The health
/// and anonymous/forbidden tests need no database: auth runs before any
/// handler touches it.
/// </summary>
public sealed class PlanningApiTests : IClassFixture<TestFixture>, IDisposable
{
    private const string TestSigningKey = "test-signing-key-that-is-long-enough-0123456789";
    private const string TestIssuer = "anaya-test";
    private const string TestAudience = "anaya-test";

    // Fixed acting user: the token sub claim is the acting user's id.
    private static readonly Guid TestUserId = Guid.Parse("11111111-1111-1111-1111-111111111111");

    private readonly TestFixture _fixture;
    private readonly PlanningApiFactory _factory;

    public PlanningApiTests(TestFixture fixture)
    {
        _fixture = fixture;
        _factory = new PlanningApiFactory(fixture);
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
    public async Task Anonymous_ListPlans_Returns401()
    {
        using var client = _factory.CreateClient();

        var response = await client.GetAsync("/api/plans");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Anonymous_GetForecast_Returns401()
    {
        using var client = _factory.CreateClient();

        var response = await client.GetAsync($"/api/forecasts/{Guid.NewGuid()}");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task ReadOnlyToken_CreatePlan_Returns403()
    {
        using var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", CreateAccessToken("planning.read"));

        var response = await client.PostAsJsonAsync("/api/plans", new
        {
            planType = "SALES",
            period = "2026-12",
            storeId = (Guid?)null,
        });

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task CreatePlan_InvalidBody_Returns400()
    {
        using var client = AuthenticatedClient();

        var response = await client.PostAsJsonAsync("/api/plans", new
        {
            planType = "",
            period = "2026-12",
            storeId = (Guid?)null,
        });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [RequiresPostgres]
    public async Task FullFlow_OverHttp_Plan_Forecast_Actual_Evaluate_Suggestion_Approve()
    {
        var period = "2026-" + Guid.NewGuid().ToString("N")[..4];
        var skuId = Guid.NewGuid();
        var storeId = Guid.NewGuid();

        try
        {
            using var client = AuthenticatedClient();

            // Plan → approve.
            var plan = await client.PostAsJsonAsync("/api/plans", new
            {
                planType = "SALES",
                period,
                storeId,
            });
            plan.StatusCode.Should().Be(HttpStatusCode.Created);
            var planBody = await plan.Content.ReadFromJsonAsync<JsonElement>();
            planBody.GetProperty("status").GetString().Should().Be("DRAFT");
            var planId = planBody.GetProperty("id").GetGuid();

            var approved = await client.PostAsync($"/api/plans/{planId}/approve", null);
            approved.StatusCode.Should().Be(HttpStatusCode.OK);
            var approvedBody = await approved.Content.ReadFromJsonAsync<JsonElement>();
            approvedBody.GetProperty("status").GetString().Should().Be("APPROVED");

            // Forecast → record actual → evaluate (K47 on this one row:
            // WAPE = |96 − 120| / 96 × 100 = 25; Bias = 25).
            var forecast = await client.PostAsJsonAsync("/api/forecasts", new
            {
                skuId,
                storeId,
                period,
                forecastQty = 120m,
            });
            forecast.StatusCode.Should().Be(HttpStatusCode.Created);
            var forecastBody = await forecast.Content.ReadFromJsonAsync<JsonElement>();
            var forecastId = forecastBody.GetProperty("id").GetGuid();

            var actual = await client.PostAsJsonAsync($"/api/forecasts/{forecastId}/record-actual", new
            {
                actualQty = 96m,
            });
            actual.StatusCode.Should().Be(HttpStatusCode.OK);
            var actualBody = await actual.Content.ReadFromJsonAsync<JsonElement>();
            actualBody.GetProperty("actualQty").GetDecimal().Should().Be(96m);

            var evaluation = await client.PostAsJsonAsync("/api/forecast-evaluations", new
            {
                forecastId,
                wape = 25m,
                bias = 25m,
            });
            evaluation.StatusCode.Should().Be(HttpStatusCode.Created);
            var evaluationBody = await evaluation.Content.ReadFromJsonAsync<JsonElement>();
            evaluationBody.GetProperty("wape").GetDecimal().Should().Be(25m);
            evaluationBody.GetProperty("bias").GetDecimal().Should().Be(25m);

            // Suggestion → approve (ApprovedBy is the token's user) →
            // mark-ordered. Approval never orders stock by itself.
            var suggestion = await client.PostAsJsonAsync("/api/replenishment-suggestions", new
            {
                skuId,
                storeId,
                suggestedQty = 50m,
                reason = "Low stock",
            });
            suggestion.StatusCode.Should().Be(HttpStatusCode.Created);
            var suggestionBody = await suggestion.Content.ReadFromJsonAsync<JsonElement>();
            suggestionBody.GetProperty("status").GetString().Should().Be("PENDING");
            var suggestionId = suggestionBody.GetProperty("id").GetGuid();

            var approvedSuggestion = await client.PostAsync(
                $"/api/replenishment-suggestions/{suggestionId}/approve", null);
            approvedSuggestion.StatusCode.Should().Be(HttpStatusCode.OK);
            var approvedSuggestionBody = await approvedSuggestion.Content.ReadFromJsonAsync<JsonElement>();
            approvedSuggestionBody.GetProperty("status").GetString().Should().Be("APPROVED");
            approvedSuggestionBody.GetProperty("approvedBy").GetGuid().Should().Be(TestUserId);

            var ordered = await client.PostAsync(
                $"/api/replenishment-suggestions/{suggestionId}/mark-ordered", null);
            ordered.StatusCode.Should().Be(HttpStatusCode.OK);
            var orderedBody = await ordered.Content.ReadFromJsonAsync<JsonElement>();
            orderedBody.GetProperty("status").GetString().Should().Be("ORDERED");

            // OTB budget → record spending (past the budget is recorded,
            // not refused — a budget is a planning figure only).
            var budget = await client.PostAsJsonAsync("/api/otb-budgets", new
            {
                period,
                categoryId = (Guid?)null,
                budgetAmount = 10000m,
            });
            budget.StatusCode.Should().Be(HttpStatusCode.Created);
            var budgetBody = await budget.Content.ReadFromJsonAsync<JsonElement>();
            var budgetId = budgetBody.GetProperty("id").GetGuid();

            var spent = await client.PostAsJsonAsync($"/api/otb-budgets/{budgetId}/record-spending", new
            {
                amount = 25000m,
            });
            spent.StatusCode.Should().Be(HttpStatusCode.OK);
            var spentBody = await spent.Content.ReadFromJsonAsync<JsonElement>();
            spentBody.GetProperty("spentAmount").GetDecimal().Should().Be(25000m);

            // Assortment → delist → relist.
            var assortment = await client.PostAsJsonAsync("/api/assortments", new
            {
                storeId,
                skuId,
                effectiveFrom = "2026-12-01",
            });
            assortment.StatusCode.Should().Be(HttpStatusCode.Created);
            var assortmentBody = await assortment.Content.ReadFromJsonAsync<JsonElement>();
            assortmentBody.GetProperty("status").GetString().Should().Be("LISTED");
            var assortmentId = assortmentBody.GetProperty("id").GetGuid();

            var delisted = await client.PostAsync($"/api/assortments/{assortmentId}/delist", null);
            delisted.StatusCode.Should().Be(HttpStatusCode.OK);
            var delistedBody = await delisted.Content.ReadFromJsonAsync<JsonElement>();
            delistedBody.GetProperty("status").GetString().Should().Be("DELISTED");

            var relisted = await client.PostAsync($"/api/assortments/{assortmentId}/relist", null);
            relisted.StatusCode.Should().Be(HttpStatusCode.OK);
            var relistedBody = await relisted.Content.ReadFromJsonAsync<JsonElement>();
            relistedBody.GetProperty("status").GetString().Should().Be("LISTED");

            // The outbox rows were written in the same transactions.
            using var db = _fixture.CreateDbContext();
            var outboxRows = await db.OutboxEvents
                .Where(e => e.TenantId == _fixture.TenantId)
                .ToListAsync();
            outboxRows.Should().Contain(e => e.EventType == "PlanCreated");
            outboxRows.Should().Contain(e => e.EventType == "PlanApproved");
            outboxRows.Should().Contain(e => e.EventType == "ForecastRecorded");
            outboxRows.Should().Contain(e => e.EventType == "ForecastEvaluated");
            outboxRows.Should().Contain(e => e.EventType == "ReplenishmentSuggested");
            outboxRows.Should().Contain(e => e.EventType == "ReplenishmentApproved");
            outboxRows.Should().Contain(e => e.EventType == "ReplenishmentOrdered");
            outboxRows.Should().Contain(e => e.EventType == "OtbBudgetSet");
            outboxRows.Should().Contain(e => e.EventType == "OtbSpendingRecorded");
            outboxRows.Should().Contain(e => e.EventType == "AssortmentListed");
            outboxRows.Should().Contain(e => e.EventType == "AssortmentDelisted");
            outboxRows.Should().OnlyContain(e => e.Status == "PENDING");
        }
        finally
        {
            await DeletePlanningDataAsync(_fixture.TenantId);
        }
    }

    [RequiresPostgres]
    public async Task PlanFlow_Update_Approve_DeleteGuards()
    {
        var period = "2026-" + Guid.NewGuid().ToString("N")[..4];

        try
        {
            using var client = AuthenticatedClient();

            var created = await client.PostAsJsonAsync("/api/plans", new
            {
                planType = "SALES",
                period,
                storeId = (Guid?)null,
            });
            created.StatusCode.Should().Be(HttpStatusCode.Created);
            var body = await created.Content.ReadFromJsonAsync<JsonElement>();
            var planId = body.GetProperty("id").GetGuid();

            // Update the period while DRAFT.
            var updated = await client.PutAsJsonAsync($"/api/plans/{planId}", new
            {
                period = period + "-X",
                storeId = (Guid?)null,
            });
            updated.StatusCode.Should().Be(HttpStatusCode.OK);
            var updatedBody = await updated.Content.ReadFromJsonAsync<JsonElement>();
            updatedBody.GetProperty("period").GetString().Should().Be(period + "-X");

            // Approve it: an APPROVED plan is never edited or deleted.
            var approved = await client.PostAsync($"/api/plans/{planId}/approve", null);
            approved.StatusCode.Should().Be(HttpStatusCode.OK);

            var editApproved = await client.PutAsJsonAsync($"/api/plans/{planId}", new
            {
                period,
                storeId = (Guid?)null,
            });
            editApproved.StatusCode.Should().Be(HttpStatusCode.BadRequest);

            var deleteApproved = await client.DeleteAsync($"/api/plans/{planId}");
            deleteApproved.StatusCode.Should().Be(HttpStatusCode.Conflict);

            // A DRAFT plan deletes cleanly.
            var draft = await client.PostAsJsonAsync("/api/plans", new
            {
                planType = "OTB",
                period,
                storeId = (Guid?)null,
            });
            draft.StatusCode.Should().Be(HttpStatusCode.Created);
            var draftBody = await draft.Content.ReadFromJsonAsync<JsonElement>();
            var draftId = draftBody.GetProperty("id").GetGuid();

            var deleted = await client.DeleteAsync($"/api/plans/{draftId}");
            deleted.StatusCode.Should().Be(HttpStatusCode.NoContent);

            var gone = await client.GetAsync($"/api/plans/{draftId}");
            gone.StatusCode.Should().Be(HttpStatusCode.NotFound);
        }
        finally
        {
            await DeletePlanningDataAsync(_fixture.TenantId);
        }
    }

    [RequiresPostgres]
    public async Task ForecastFlow_Duplicate_Update_EvaluatedGuards()
    {
        var period = "2026-" + Guid.NewGuid().ToString("N")[..4];
        var skuId = Guid.NewGuid();
        var storeId = Guid.NewGuid();

        try
        {
            using var client = AuthenticatedClient();

            var created = await client.PostAsJsonAsync("/api/forecasts", new
            {
                skuId,
                storeId,
                period,
                forecastQty = 120m,
            });
            created.StatusCode.Should().Be(HttpStatusCode.Created);
            var body = await created.Content.ReadFromJsonAsync<JsonElement>();
            var forecastId = body.GetProperty("id").GetGuid();

            // Duplicate (SKU, store, period) → 409.
            var duplicate = await client.PostAsJsonAsync("/api/forecasts", new
            {
                skuId,
                storeId,
                period,
                forecastQty = 200m,
            });
            duplicate.StatusCode.Should().Be(HttpStatusCode.Conflict);

            // Update the quantity, then record the actual.
            var updated = await client.PutAsJsonAsync($"/api/forecasts/{forecastId}", new
            {
                forecastQty = 140m,
            });
            updated.StatusCode.Should().Be(HttpStatusCode.OK);
            var updatedBody = await updated.Content.ReadFromJsonAsync<JsonElement>();
            updatedBody.GetProperty("forecastQty").GetDecimal().Should().Be(140m);

            var actual = await client.PostAsJsonAsync($"/api/forecasts/{forecastId}/record-actual", new
            {
                actualQty = 96m,
            });
            actual.StatusCode.Should().Be(HttpStatusCode.OK);

            // Evaluate it: a measured record is no longer edited or deleted.
            var evaluation = await client.PostAsJsonAsync("/api/forecast-evaluations", new
            {
                forecastId,
                wape = 31.43m,
                bias = 45.83m,
            });
            evaluation.StatusCode.Should().Be(HttpStatusCode.Created);

            var editEvaluated = await client.PutAsJsonAsync($"/api/forecasts/{forecastId}", new
            {
                forecastQty = 150m,
            });
            editEvaluated.StatusCode.Should().Be(HttpStatusCode.BadRequest);

            var recordEvaluated = await client.PostAsJsonAsync($"/api/forecasts/{forecastId}/record-actual", new
            {
                actualQty = 100m,
            });
            recordEvaluated.StatusCode.Should().Be(HttpStatusCode.BadRequest);

            var deleteEvaluated = await client.DeleteAsync($"/api/forecasts/{forecastId}");
            deleteEvaluated.StatusCode.Should().Be(HttpStatusCode.Conflict);
        }
        finally
        {
            await DeletePlanningDataAsync(_fixture.TenantId);
        }
    }

    [RequiresPostgres]
    public async Task SuggestionFlow_Approve_Reject_MarkOrdered_DeleteGuards()
    {
        var skuId = Guid.NewGuid();
        var storeId = Guid.NewGuid();

        try
        {
            using var client = AuthenticatedClient();

            var created = await client.PostAsJsonAsync("/api/replenishment-suggestions", new
            {
                skuId,
                storeId,
                suggestedQty = 50m,
                reason = (string?)null,
            });
            created.StatusCode.Should().Be(HttpStatusCode.Created);
            var body = await created.Content.ReadFromJsonAsync<JsonElement>();
            var suggestionId = body.GetProperty("id").GetGuid();

            var approved = await client.PostAsync(
                $"/api/replenishment-suggestions/{suggestionId}/approve", null);
            approved.StatusCode.Should().Be(HttpStatusCode.OK);
            var approvedBody = await approved.Content.ReadFromJsonAsync<JsonElement>();
            approvedBody.GetProperty("approvedBy").GetGuid().Should().Be(TestUserId);

            // An APPROVED suggestion is a decision record and is never deleted.
            var deleteApproved = await client.DeleteAsync($"/api/replenishment-suggestions/{suggestionId}");
            deleteApproved.StatusCode.Should().Be(HttpStatusCode.Conflict);

            // A second suggestion, rejected, then ordered is refused.
            var second = await client.PostAsJsonAsync("/api/replenishment-suggestions", new
            {
                skuId = Guid.NewGuid(),
                storeId,
                suggestedQty = 20m,
                reason = (string?)null,
            });
            second.StatusCode.Should().Be(HttpStatusCode.Created);
            var secondBody = await second.Content.ReadFromJsonAsync<JsonElement>();
            var secondId = secondBody.GetProperty("id").GetGuid();

            var rejected = await client.PostAsync(
                $"/api/replenishment-suggestions/{secondId}/reject", null);
            rejected.StatusCode.Should().Be(HttpStatusCode.OK);
            var rejectedBody = await rejected.Content.ReadFromJsonAsync<JsonElement>();
            rejectedBody.GetProperty("status").GetString().Should().Be("REJECTED");

            var orderRejected = await client.PostAsync(
                $"/api/replenishment-suggestions/{secondId}/mark-ordered", null);
            orderRejected.StatusCode.Should().Be(HttpStatusCode.BadRequest);

            // A PENDING suggestion deletes cleanly.
            var pending = await client.PostAsJsonAsync("/api/replenishment-suggestions", new
            {
                skuId = Guid.NewGuid(),
                storeId,
                suggestedQty = 10m,
                reason = (string?)null,
            });
            pending.StatusCode.Should().Be(HttpStatusCode.Created);
            var pendingBody = await pending.Content.ReadFromJsonAsync<JsonElement>();
            var pendingId = pendingBody.GetProperty("id").GetGuid();

            var deleted = await client.DeleteAsync($"/api/replenishment-suggestions/{pendingId}");
            deleted.StatusCode.Should().Be(HttpStatusCode.NoContent);
        }
        finally
        {
            await DeletePlanningDataAsync(_fixture.TenantId);
        }
    }

    [RequiresPostgres]
    public async Task AssortmentFlow_Duplicate_Delist_Relist_DeleteGuards()
    {
        var storeId = Guid.NewGuid();
        var skuId = Guid.NewGuid();

        try
        {
            using var client = AuthenticatedClient();

            var created = await client.PostAsJsonAsync("/api/assortments", new
            {
                storeId,
                skuId,
                effectiveFrom = "2026-12-01",
            });
            created.StatusCode.Should().Be(HttpStatusCode.Created);
            var body = await created.Content.ReadFromJsonAsync<JsonElement>();
            var assortmentId = body.GetProperty("id").GetGuid();

            // Duplicate (store, SKU) → 409.
            var duplicate = await client.PostAsJsonAsync("/api/assortments", new
            {
                storeId,
                skuId,
                effectiveFrom = "2027-01-01",
            });
            duplicate.StatusCode.Should().Be(HttpStatusCode.Conflict);

            var delisted = await client.PostAsync($"/api/assortments/{assortmentId}/delist", null);
            delisted.StatusCode.Should().Be(HttpStatusCode.OK);
            var delistedBody = await delisted.Content.ReadFromJsonAsync<JsonElement>();
            delistedBody.GetProperty("status").GetString().Should().Be("DELISTED");

            var again = await client.PostAsync($"/api/assortments/{assortmentId}/delist", null);
            again.StatusCode.Should().Be(HttpStatusCode.BadRequest);

            var relisted = await client.PostAsync($"/api/assortments/{assortmentId}/relist", null);
            relisted.StatusCode.Should().Be(HttpStatusCode.OK);

            // A LISTED assortment is a live listing and is never deleted outright.
            var deleteListed = await client.DeleteAsync($"/api/assortments/{assortmentId}");
            deleteListed.StatusCode.Should().Be(HttpStatusCode.Conflict);

            // Delist it, then delete.
            var delistedAgain = await client.PostAsync($"/api/assortments/{assortmentId}/delist", null);
            delistedAgain.StatusCode.Should().Be(HttpStatusCode.OK);

            var deleted = await client.DeleteAsync($"/api/assortments/{assortmentId}");
            deleted.StatusCode.Should().Be(HttpStatusCode.NoContent);

            var gone = await client.GetAsync($"/api/assortments/{assortmentId}");
            gone.StatusCode.Should().Be(HttpStatusCode.NotFound);
        }
        finally
        {
            await DeletePlanningDataAsync(_fixture.TenantId);
        }
    }

    [RequiresPostgres]
    public async Task OtbBudgetFlow_Update_RecordSpending_DeleteGuards()
    {
        var period = "2026-" + Guid.NewGuid().ToString("N")[..4];

        try
        {
            using var client = AuthenticatedClient();

            var created = await client.PostAsJsonAsync("/api/otb-budgets", new
            {
                period,
                categoryId = (Guid?)null,
                budgetAmount = 10000m,
            });
            created.StatusCode.Should().Be(HttpStatusCode.Created);
            var body = await created.Content.ReadFromJsonAsync<JsonElement>();
            var budgetId = body.GetProperty("id").GetGuid();

            var updated = await client.PutAsJsonAsync($"/api/otb-budgets/{budgetId}", new
            {
                budgetAmount = 15000m,
                categoryId = (Guid?)null,
            });
            updated.StatusCode.Should().Be(HttpStatusCode.OK);
            var updatedBody = await updated.Content.ReadFromJsonAsync<JsonElement>();
            updatedBody.GetProperty("budgetAmount").GetDecimal().Should().Be(15000m);

            // Spending past the budget is recorded, not refused.
            var spent = await client.PostAsJsonAsync($"/api/otb-budgets/{budgetId}/record-spending", new
            {
                amount = 20000m,
            });
            spent.StatusCode.Should().Be(HttpStatusCode.OK);
            var spentBody = await spent.Content.ReadFromJsonAsync<JsonElement>();
            spentBody.GetProperty("spentAmount").GetDecimal().Should().Be(20000m);

            // A budget with recorded spending is a spent record and is
            // never deleted.
            var deleteSpent = await client.DeleteAsync($"/api/otb-budgets/{budgetId}");
            deleteSpent.StatusCode.Should().Be(HttpStatusCode.Conflict);

            // A budget with no spending deletes cleanly.
            var clean = await client.PostAsJsonAsync("/api/otb-budgets", new
            {
                period,
                categoryId = (Guid?)null,
                budgetAmount = 5000m,
            });
            clean.StatusCode.Should().Be(HttpStatusCode.Created);
            var cleanBody = await clean.Content.ReadFromJsonAsync<JsonElement>();
            var cleanId = cleanBody.GetProperty("id").GetGuid();

            var deleted = await client.DeleteAsync($"/api/otb-budgets/{cleanId}");
            deleted.StatusCode.Should().Be(HttpStatusCode.NoContent);
        }
        finally
        {
            await DeletePlanningDataAsync(_fixture.TenantId);
        }
    }

    [RequiresPostgres]
    public async Task GetUnknownIds_Return404()
    {
        try
        {
            using var client = AuthenticatedClient();
            var unknown = Guid.NewGuid();

            (await client.GetAsync($"/api/plans/{unknown}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
            (await client.GetAsync($"/api/forecasts/{unknown}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
            (await client.GetAsync($"/api/forecast-evaluations/{unknown}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
            (await client.GetAsync($"/api/replenishment-suggestions/{unknown}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
            (await client.GetAsync($"/api/assortments/{unknown}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
            (await client.GetAsync($"/api/otb-budgets/{unknown}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        }
        finally
        {
            await DeletePlanningDataAsync(_fixture.TenantId);
        }
    }

    [RequiresPostgres]
    public async Task ListEndpoints_ReturnPagedShape()
    {
        var period = "2026-" + Guid.NewGuid().ToString("N")[..4];

        try
        {
            using var client = AuthenticatedClient();

            var created = await client.PostAsJsonAsync("/api/plans", new
            {
                planType = "SALES",
                period,
                storeId = (Guid?)null,
            });
            created.StatusCode.Should().Be(HttpStatusCode.Created);

            var listed = await client.GetAsync("/api/plans?page=1&pageSize=20");
            listed.StatusCode.Should().Be(HttpStatusCode.OK);
            var body = await listed.Content.ReadFromJsonAsync<JsonElement>();
            body.GetProperty("total").GetInt32().Should().Be(1);
            body.GetProperty("items").GetArrayLength().Should().Be(1);

            var filtered = await client.GetAsync(
                "/api/plans?planType=OTB&page=1&pageSize=20");
            filtered.StatusCode.Should().Be(HttpStatusCode.OK);
            var filteredBody = await filtered.Content.ReadFromJsonAsync<JsonElement>();
            filteredBody.GetProperty("total").GetInt32().Should().Be(0);

            var forecasts = await client.GetAsync("/api/forecasts?page=1&pageSize=20");
            forecasts.StatusCode.Should().Be(HttpStatusCode.OK);
            var forecastsBody = await forecasts.Content.ReadFromJsonAsync<JsonElement>();
            forecastsBody.GetProperty("total").GetInt32().Should().Be(0);
        }
        finally
        {
            await DeletePlanningDataAsync(_fixture.TenantId);
        }
    }

    private HttpClient AuthenticatedClient()
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue(
                "Bearer", CreateAccessToken("planning.read", "planning.write"));
        return client;
    }

    /// <summary>
    /// Mints a platform JWT the way Identity's JwtTokenService does
    /// (HMAC-SHA256, sub + tenant_id + email + repeated perm claims),
    /// signed with the test key the factory configures the Api to
    /// validate. Planning never mints tokens in production — this is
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

    private static async Task DeletePlanningDataAsync(Guid tenantId)
    {
        var connectionString = Environment.GetEnvironmentVariable("PLANNING_TEST_CONNECTION");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return;
        }

        try
        {
            using var connection = new NpgsqlConnection(connectionString);
            await connection.OpenAsync();

            // Evaluations first: the FK to forecasts is Restrict.
            string[] tables =
            {
                "forecast_evaluations",
                "forecasts",
                "plans",
                "replenishment_suggestions",
                "otb_budgets",
                "assortments",
                "outbox_events",
                "inbox_events",
            };

            foreach (var table in tables)
            {
                try
                {
                    using var command = new NpgsqlCommand(
                        $"DELETE FROM planning.{table} WHERE tenant_id = @t", connection);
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

    private sealed class PlanningApiFactory : WebApplicationFactory<Program>
    {
        private readonly TestFixture _fixture;

        public PlanningApiFactory(TestFixture fixture)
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
                    Environment.GetEnvironmentVariable("PLANNING_TEST_CONNECTION");
                if (!string.IsNullOrWhiteSpace(connectionString))
                {
                    overrides["ConnectionStrings:Planning"] = connectionString;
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
                    ["ConnectionStrings:Planning"] =
                        "Host=127.0.0.1;Port=1;Database=anaya_planning;Username=postgres;Password=<redacted>",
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
