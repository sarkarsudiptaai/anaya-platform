// Dependency: WebApplicationFactory<Program> needs the Finance API's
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
using Anaya.Finance.Infrastructure;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.IdentityModel.Tokens;
using Npgsql;
using Xunit;

namespace Anaya.Finance.Tests;

/// <summary>
/// End-to-end HTTP tests for the Finance API, running the real application
/// in memory against a real PostgreSQL database. Auth is ENFORCED
/// (blueprint §8: JWT bearer <redacted> a fallback policy requiring an
/// authenticated user on every controller; [AllowAnonymous] only on
/// /health and /health/ready). Tests mint their own platform JWTs with
/// the test signing key — the same key/issuer/audience the Api
/// validates — so no Identity service or Keycloak is needed: Finance only
/// validates Identity's tokens, it never logs anyone in.
///
/// The API is pointed at the test database and the fixture tenant by
/// overriding the app's configuration in memory:
///   ConnectionStrings:Finance = FINANCE_TEST_CONNECTION (only when set)
///   Tenancy:DefaultTenantId     = fixture TenantId
///   Jwt:SigningKey/Issuer/Audience/AccessTokenMinutes/RefreshTokenDays
///     = fixed test values (a signing key of 32+ chars, so startup's
///     fail-fast key check passes without depending on appsettings files).
/// Tokens carry a tenant_id claim equal to the fixture tenant id, so the
/// HttpContextTenantProvider stamps every row with it and the fixture
/// cleanup (plus DeleteFinanceDataAsync below) can remove them. The
/// token's sub claim is a fixed Guid.
///
/// The full-flow test drives the whole money lifecycle over HTTP: GL
/// accounts → journal entry → lines → post → payable → payments (partial
/// then full, with an overpayment refused) → settlement → complete →
/// reconcile, checking the outbox rows at the end. Separate tests drive
/// the GL account flow (including the guarded delete), the budget flow,
/// the bank account flow, the overdue sweeps, and the journal-entry
/// idempotency replay (200, same id) and duplicate-number 409.
///
/// VERIFIED endpoint surface (read from Anaya.Finance.Api on 2026-12-04 —
/// controllers declare their own explicit routes):
///   GET  /api/gl-accounts → 200, body { items, page, pageSize, total }
///        (finance.read)
///   GET  /api/gl-accounts/{id} → 200 (finance.read)
///   POST /api/gl-accounts → 201, body is the response DTO (finance.write)
///   PUT  /api/gl-accounts/{id} → 200 (finance.write)
///   POST /api/gl-accounts/{id}/activate, /deactivate → 200 (finance.write)
///   DELETE /api/gl-accounts/{id} → 204 (finance.write)
///   GET  /api/journal-entries → 200 (finance.read)
///   GET  /api/journal-entries/{id} → 200 (finance.read)
///   GET  /api/journal-entries/{id}/lines → 200 (finance.read)
///   POST /api/journal-entries → 201, replay → 200 with the original
///        entry (finance.write)
///   PUT  /api/journal-entries/{id} → 200 (finance.write)
///   POST /api/journal-entries/{id}/lines → 201 (finance.write)
///   DELETE /api/journal-entries/{id}/lines/{lineId} → 204 (finance.write)
///   POST /api/journal-entries/{id}/post, /reverse → 200 (finance.write)
///   DELETE /api/journal-entries/{id} → 204 (finance.write)
///   GET  /api/payables → 200 (finance.read)
///   GET  /api/payables/{id} → 200 (finance.read)
///   POST /api/payables → 201 (finance.write)
///   PUT  /api/payables/{id} → 200 (finance.write)
///   POST /api/payables/mark-overdue → 200, body is the count (finance.write)
///   GET  /api/receivables → 200 (finance.read)
///   GET  /api/receivables/{id} → 200 (finance.read)
///   POST /api/receivables → 201 (finance.write)
///   PUT  /api/receivables/{id} → 200 (finance.write)
///   POST /api/receivables/mark-overdue → 200, body is the count
///        (finance.write)
///   GET  /api/payments → 200 (finance.read)
///   GET  /api/payments/{id} → 200 (finance.read)
///   POST /api/payments → 201 (finance.write)
///   GET  /api/settlements → 200 (finance.read)
///   GET  /api/settlements/{id} → 200 (finance.read)
///   POST /api/settlements → 201 (finance.write)
///   POST /api/settlements/{id}/complete, /fail, /reconcile → 200
///        (finance.write)
///   GET  /api/bank-accounts → 200 (finance.read)
///   GET  /api/bank-accounts/{id} → 200 (finance.read)
///   POST /api/bank-accounts → 201 (finance.write)
///   PUT  /api/bank-accounts/{id} → 200 (finance.write)
///   POST /api/bank-accounts/{id}/activate, /deactivate → 200 (finance.write)
///   DELETE /api/bank-accounts/{id} → 204 (finance.write)
///   GET  /api/budgets → 200 (finance.read)
///   GET  /api/budgets/{id} → 200 (finance.read)
///   POST /api/budgets → 201 (finance.write)
///   PUT  /api/budgets/{id} → 200 (finance.write)
///   POST /api/budgets/{id}/approve → 200 (finance.write)
///   DELETE /api/budgets/{id} → 204 (finance.write)
///   Status mapping: validation → 400, not_found → 404, conflict → 409,
///   missing/invalid token → 401, authenticated but lacking the
///   permission → 403.
///   Request bodies are the *Request records, camelCase JSON, exactly as
///   the exit-check Swagger flow sends them. GL codes and journal entry
///   numbers are unique per tenant, so every test uses a Guid suffix.
/// Tests that touch data need PostgreSQL — see
/// <see cref="RequiresPostgresAttribute"/> and tests/README.md. The health
/// and anonymous/forbidden tests need no database: auth runs before any
/// handler touches it.
/// </summary>
public sealed class FinanceApiTests : IClassFixture<TestFixture>, IDisposable
{
    private const string TestSigningKey = "test-signing-key-that-is-long-enough-0123456789";
    private const string TestIssuer = "anaya-test";
    private const string TestAudience = "anaya-test";

    // Fixed acting user: the token sub claim is the acting user's id.
    private static readonly Guid TestUserId = Guid.Parse("11111111-1111-1111-1111-111111111111");

    private readonly TestFixture _fixture;
    private readonly FinanceApiFactory _factory;

    public FinanceApiTests(TestFixture fixture)
    {
        _fixture = fixture;
        _factory = new FinanceApiFactory(fixture);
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
    public async Task Anonymous_ListGlAccounts_Returns401()
    {
        using var client = _factory.CreateClient();

        var response = await client.GetAsync("/api/gl-accounts");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Anonymous_GetJournalEntry_Returns401()
    {
        using var client = _factory.CreateClient();

        var response = await client.GetAsync($"/api/journal-entries/{Guid.NewGuid()}");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task ReadOnlyToken_CreateGlAccount_Returns403()
    {
        using var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", CreateAccessToken("finance.read"));

        var response = await client.PostAsJsonAsync("/api/gl-accounts", new
        {
            code = "1000",
            name = "Cash",
            accountType = "ASSET",
            parentId = (Guid?)null,
        });

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task CreateGlAccount_InvalidBody_Returns400()
    {
        using var client = AuthenticatedClient();

        // An empty code fails validation before any handler touches the
        // database.
        var response = await client.PostAsJsonAsync("/api/gl-accounts", new
        {
            code = "",
            name = "Cash",
            accountType = "ASSET",
            parentId = (Guid?)null,
        });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [RequiresPostgres]
    public async Task GetUnknownIds_Return404()
    {
        using var client = AuthenticatedClient();

        try
        {
            foreach (var path in new[]
            {
                $"/api/gl-accounts/{Guid.NewGuid()}",
                $"/api/journal-entries/{Guid.NewGuid()}",
                $"/api/journal-entries/{Guid.NewGuid()}/lines",
                $"/api/payables/{Guid.NewGuid()}",
                $"/api/receivables/{Guid.NewGuid()}",
                $"/api/payments/{Guid.NewGuid()}",
                $"/api/settlements/{Guid.NewGuid()}",
                $"/api/bank-accounts/{Guid.NewGuid()}",
                $"/api/budgets/{Guid.NewGuid()}",
            })
            {
                var response = await client.GetAsync(path);
                response.StatusCode.Should().Be(HttpStatusCode.NotFound);
            }
        }
        finally
        {
            await DeleteFinanceDataAsync(_fixture.TenantId);
        }
    }

    [RequiresPostgres]
    public async Task ListEndpoints_Return200_WithPagedShape()
    {
        using var client = AuthenticatedClient();
        var suffix = Guid.NewGuid().ToString("N")[..8];

        try
        {
            var accountId = await CreateGlAccountAsync(client, "1000-" + suffix, "ASSET");
            var entryId = await CreateJournalEntryAsync(client, "JE-" + suffix, null);
            var payableId = await CreatePayableAsync(client, 1780m, "2026-12-31");
            var receivableId = await CreateReceivableAsync(client, 2500m, "2026-12-31");
            await AddJournalLineAsync(client, entryId, accountId, 100m, 0m);

            foreach (var path in new[]
            {
                "/api/gl-accounts",
                "/api/journal-entries",
                $"/api/journal-entries/{entryId}/lines",
                "/api/payables",
                "/api/receivables",
                "/api/payments",
                "/api/settlements",
                "/api/bank-accounts",
                "/api/budgets",
            })
            {
                var response = await client.GetAsync(path);
                response.StatusCode.Should().Be(HttpStatusCode.OK);
                var listBody = await response.Content.ReadFromJsonAsync<JsonElement>();
                listBody.GetProperty("items").ValueKind.Should().Be(JsonValueKind.Array);
                listBody.GetProperty("total").GetInt32().Should().BeGreaterThanOrEqualTo(0);
            }

            foreach (var path in new[]
            {
                $"/api/gl-accounts/{accountId}",
                $"/api/journal-entries/{entryId}",
                $"/api/payables/{payableId}",
                $"/api/receivables/{receivableId}",
            })
            {
                var response = await client.GetAsync(path);
                response.StatusCode.Should().Be(HttpStatusCode.OK);
            }

            // The status filter narrows the journal list to the DRAFT entry.
            var filtered = await client.GetAsync("/api/journal-entries?status=DRAFT");
            var filteredBody = await filtered.Content.ReadFromJsonAsync<JsonElement>();
            filteredBody.GetProperty("total").GetInt32().Should().BeGreaterThanOrEqualTo(1);
        }
        finally
        {
            await DeleteFinanceDataAsync(_fixture.TenantId);
        }
    }

    [RequiresPostgres]
    public async Task FullFlow_GlAccount_Journal_Post_Payable_Payments_Settlement_OverHttp()
    {
        using var client = AuthenticatedClient();
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var sourceId = Guid.NewGuid();

        try
        {
            var cashId = await CreateGlAccountAsync(client, "CASH-" + suffix, "ASSET");
            var revenueId = await CreateGlAccountAsync(client, "REV-" + suffix, "REVENUE");

            var entryId = await CreateJournalEntryAsync(client, "JE-" + suffix, "KEY-" + suffix,
                sourceId, "Day sale");

            await AddJournalLineAsync(client, entryId, cashId, 330m, 0m);
            await AddJournalLineAsync(client, entryId, revenueId, 0m, 330m);

            var lines = await client.GetAsync($"/api/journal-entries/{entryId}/lines");
            var linesBody = await lines.Content.ReadFromJsonAsync<JsonElement>();
            linesBody.GetProperty("total").GetInt32().Should().Be(2);

            // An unbalanced entry cannot post: a second entry with only a
            // debit line is refused.
            var unbalancedId = await CreateJournalEntryAsync(client, "JE-U-" + suffix, null);
            await AddJournalLineAsync(client, unbalancedId, cashId, 100m, 0m);
            var unbalancedPost = await client.PostAsync(
                $"/api/journal-entries/{unbalancedId}/post", null);
            unbalancedPost.StatusCode.Should().Be(HttpStatusCode.BadRequest);

            var posted = await client.PostAsync($"/api/journal-entries/{entryId}/post", null);
            posted.StatusCode.Should().Be(HttpStatusCode.OK);
            var postedBody = await posted.Content.ReadFromJsonAsync<JsonElement>();
            postedBody.GetProperty("status").GetString().Should().Be("POSTED");

            // A posted entry can no longer be edited or deleted.
            var updatePosted = await client.PutAsJsonAsync($"/api/journal-entries/{entryId}", new
            {
                narration = "Changed",
                entryDate = "2026-12-05",
            });
            updatePosted.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            var deletePosted = await client.DeleteAsync($"/api/journal-entries/{entryId}");
            deletePosted.StatusCode.Should().Be(HttpStatusCode.BadRequest);

            var payableId = await CreatePayableAsync(client, 1780m, "2026-12-31");

            var firstPayment = await client.PostAsJsonAsync("/api/payments", new
            {
                payableId,
                receivableId = (Guid?)null,
                amount = 1000m,
                method = "BANK",
                paidAt = DateTimeOffset.UtcNow,
                reference = "NEFT-1",
            });
            firstPayment.StatusCode.Should().Be(HttpStatusCode.Created);
            var firstPaymentBody = await firstPayment.Content.ReadFromJsonAsync<JsonElement>();
            firstPaymentBody.GetProperty("amount").GetDecimal().Should().Be(1000m);

            var payableAfterFirst = await client.GetAsync($"/api/payables/{payableId}");
            var payableAfterFirstBody =
                await payableAfterFirst.Content.ReadFromJsonAsync<JsonElement>();
            payableAfterFirstBody.GetProperty("status").GetString().Should().Be("PARTIAL");

            // 1000 more exceeds the 780 still outstanding.
            var overpayment = await client.PostAsJsonAsync("/api/payments", new
            {
                payableId,
                receivableId = (Guid?)null,
                amount = 1000m,
                method = "BANK",
                paidAt = DateTimeOffset.UtcNow,
                reference = (string?)null,
            });
            overpayment.StatusCode.Should().Be(HttpStatusCode.BadRequest);

            var secondPayment = await client.PostAsJsonAsync("/api/payments", new
            {
                payableId,
                receivableId = (Guid?)null,
                amount = 780m,
                method = "BANK",
                paidAt = DateTimeOffset.UtcNow,
                reference = "NEFT-2",
            });
            secondPayment.StatusCode.Should().Be(HttpStatusCode.Created);

            var payableAfterSecond = await client.GetAsync($"/api/payables/{payableId}");
            var payableAfterSecondBody =
                await payableAfterSecond.Content.ReadFromJsonAsync<JsonElement>();
            payableAfterSecondBody.GetProperty("status").GetString().Should().Be("PAID");

            var payments = await client.GetAsync($"/api/payments?payableId={payableId}");
            var paymentsBody = await payments.Content.ReadFromJsonAsync<JsonElement>();
            paymentsBody.GetProperty("total").GetInt32().Should().Be(2);

            var settlement = await client.PostAsJsonAsync("/api/settlements", new
            {
                settlementDate = "2026-12-04",
                method = "BANK",
                amount = 5330m,
            });
            settlement.StatusCode.Should().Be(HttpStatusCode.Created);
            var settlementBody = await settlement.Content.ReadFromJsonAsync<JsonElement>();
            var settlementId = settlementBody.GetProperty("id").GetGuid();
            settlementBody.GetProperty("status").GetString().Should().Be("DRAFT");

            var completed = await client.PostAsync(
                $"/api/settlements/{settlementId}/complete", null);
            completed.StatusCode.Should().Be(HttpStatusCode.OK);
            var completedBody = await completed.Content.ReadFromJsonAsync<JsonElement>();
            completedBody.GetProperty("status").GetString().Should().Be("COMPLETED");

            var reconciled = await client.PostAsync(
                $"/api/settlements/{settlementId}/reconcile", null);
            reconciled.StatusCode.Should().Be(HttpStatusCode.OK);
            var reconciledBody = await reconciled.Content.ReadFromJsonAsync<JsonElement>();
            reconciledBody.GetProperty("reconciled").GetBoolean().Should().BeTrue();

            using var db = _fixture.CreateDbContext();
            var outboxRows = await db.OutboxEvents
                .Where(e => e.TenantId == _fixture.TenantId)
                .ToListAsync();
            outboxRows.Should().Contain(e => e.EventType == "GlAccountCreated");
            outboxRows.Should().Contain(e => e.EventType == "JournalEntryPosted");
            outboxRows.Should().Contain(e => e.EventType == "PayableCreated");
            outboxRows.Should().Contain(e => e.EventType == "PaymentRecorded");
            outboxRows.Should().Contain(e => e.EventType == "SettlementCompleted");
            outboxRows.Should().OnlyContain(e => e.Status == "PENDING");
        }
        finally
        {
            await DeleteFinanceDataAsync(_fixture.TenantId);
        }
    }

    [RequiresPostgres]
    public async Task JournalEntryReplay_Returns200_WithOriginalEntry_AndDuplicateNumber_Returns409()
    {
        using var client = AuthenticatedClient();
        var suffix = Guid.NewGuid().ToString("N")[..8];

        try
        {
            var first = await client.PostAsJsonAsync("/api/journal-entries", new
            {
                entryNumber = "JE-" + suffix,
                entryDate = "2026-12-04",
                sourceType = "MANUAL",
                sourceId = Guid.NewGuid(),
                narration = (string?)null,
                idempotencyKey = "KEY-" + suffix,
            });
            first.StatusCode.Should().Be(HttpStatusCode.Created);
            var firstBody = await first.Content.ReadFromJsonAsync<JsonElement>();
            var firstId = firstBody.GetProperty("id").GetGuid();

            // Same key, different number: the original entry, 200.
            var replay = await client.PostAsJsonAsync("/api/journal-entries", new
            {
                entryNumber = "JE-R-" + suffix,
                entryDate = "2026-12-04",
                sourceType = "MANUAL",
                sourceId = Guid.NewGuid(),
                narration = (string?)null,
                idempotencyKey = "KEY-" + suffix,
            });
            replay.StatusCode.Should().Be(HttpStatusCode.OK);
            var replayBody = await replay.Content.ReadFromJsonAsync<JsonElement>();
            replayBody.GetProperty("id").GetGuid().Should().Be(firstId);
            replayBody.GetProperty("entryNumber").GetString().Should().Be("JE-" + suffix);

            // Same number, different key: a duplicate, 409.
            var duplicate = await client.PostAsJsonAsync("/api/journal-entries", new
            {
                entryNumber = "JE-" + suffix,
                entryDate = "2026-12-04",
                sourceType = "MANUAL",
                sourceId = Guid.NewGuid(),
                narration = (string?)null,
                idempotencyKey = "KEY-OTHER-" + suffix,
            });
            duplicate.StatusCode.Should().Be(HttpStatusCode.Conflict);
        }
        finally
        {
            await DeleteFinanceDataAsync(_fixture.TenantId);
        }
    }

    [RequiresPostgres]
    public async Task GlAccountFlow_CreateUpdateDeactivateActivate_GuardedDelete_OverHttp()
    {
        using var client = AuthenticatedClient();
        var suffix = Guid.NewGuid().ToString("N")[..8];

        try
        {
            var accountId = await CreateGlAccountAsync(client, "1000-" + suffix, "ASSET");

            var updated = await client.PutAsJsonAsync($"/api/gl-accounts/{accountId}", new
            {
                name = "Cash in Hand",
            });
            updated.StatusCode.Should().Be(HttpStatusCode.OK);
            var updatedBody = await updated.Content.ReadFromJsonAsync<JsonElement>();
            updatedBody.GetProperty("name").GetString().Should().Be("Cash in Hand");
            updatedBody.GetProperty("accountType").GetString().Should().Be("ASSET");

            var deactivated = await client.PostAsync(
                $"/api/gl-accounts/{accountId}/deactivate", null);
            deactivated.StatusCode.Should().Be(HttpStatusCode.OK);
            var deactivatedBody = await deactivated.Content.ReadFromJsonAsync<JsonElement>();
            deactivatedBody.GetProperty("status").GetString().Should().Be("INACTIVE");

            var deactivatedAgain = await client.PostAsync(
                $"/api/gl-accounts/{accountId}/deactivate", null);
            deactivatedAgain.StatusCode.Should().Be(HttpStatusCode.BadRequest);

            var activated = await client.PostAsync(
                $"/api/gl-accounts/{accountId}/activate", null);
            activated.StatusCode.Should().Be(HttpStatusCode.OK);
            var activatedBody = await activated.Content.ReadFromJsonAsync<JsonElement>();
            activatedBody.GetProperty("status").GetString().Should().Be("ACTIVE");

            // A child account guards the parent's delete: 409.
            var childId = await CreateGlAccountAsync(client, "1100-" + suffix, "ASSET",
                accountId);
            var deleteParent = await client.DeleteAsync($"/api/gl-accounts/{accountId}");
            deleteParent.StatusCode.Should().Be(HttpStatusCode.Conflict);

            var deleteChild = await client.DeleteAsync($"/api/gl-accounts/{childId}");
            deleteChild.StatusCode.Should().Be(HttpStatusCode.NoContent);

            var deleteParentAgain = await client.DeleteAsync($"/api/gl-accounts/{accountId}");
            deleteParentAgain.StatusCode.Should().Be(HttpStatusCode.NoContent);

            var gone = await client.GetAsync($"/api/gl-accounts/{accountId}");
            gone.StatusCode.Should().Be(HttpStatusCode.NotFound);
        }
        finally
        {
            await DeleteFinanceDataAsync(_fixture.TenantId);
        }
    }

    [RequiresPostgres]
    public async Task BudgetFlow_CreateUpdateApproveDelete_OverHttp()
    {
        using var client = AuthenticatedClient();
        var suffix = Guid.NewGuid().ToString("N")[..8];

        try
        {
            var created = await client.PostAsJsonAsync("/api/budgets", new
            {
                fiscalYear = "FY26",
                module = "PROCUREMENT",
                amount = 100000m,
            });
            created.StatusCode.Should().Be(HttpStatusCode.Created);
            var createdBody = await created.Content.ReadFromJsonAsync<JsonElement>();
            var budgetId = createdBody.GetProperty("id").GetGuid();
            createdBody.GetProperty("status").GetString().Should().Be("DRAFT");

            var updated = await client.PutAsJsonAsync($"/api/budgets/{budgetId}", new
            {
                fiscalYear = "FY27",
                module = "INVENTORY",
                amount = 200000m,
            });
            updated.StatusCode.Should().Be(HttpStatusCode.OK);
            var updatedBody = await updated.Content.ReadFromJsonAsync<JsonElement>();
            updatedBody.GetProperty("fiscalYear").GetString().Should().Be("FY27");
            updatedBody.GetProperty("amount").GetDecimal().Should().Be(200000m);

            var approved = await client.PostAsync($"/api/budgets/{budgetId}/approve", null);
            approved.StatusCode.Should().Be(HttpStatusCode.OK);
            var approvedBody = await approved.Content.ReadFromJsonAsync<JsonElement>();
            approvedBody.GetProperty("status").GetString().Should().Be("APPROVED");

            // An approved budget is frozen: no update, no delete.
            var updateApproved = await client.PutAsJsonAsync($"/api/budgets/{budgetId}", new
            {
                fiscalYear = "FY28",
                module = "INVENTORY",
                amount = 300000m,
            });
            updateApproved.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            var deleteApproved = await client.DeleteAsync($"/api/budgets/{budgetId}");
            deleteApproved.StatusCode.Should().Be(HttpStatusCode.BadRequest);

            var draft = await client.PostAsJsonAsync("/api/budgets", new
            {
                fiscalYear = "FY26-" + suffix,
                module = "PROCUREMENT",
                amount = 50000m,
            });
            draft.StatusCode.Should().Be(HttpStatusCode.Created);
            var draftBody = await draft.Content.ReadFromJsonAsync<JsonElement>();
            var draftId = draftBody.GetProperty("id").GetGuid();

            var deleted = await client.DeleteAsync($"/api/budgets/{draftId}");
            deleted.StatusCode.Should().Be(HttpStatusCode.NoContent);

            var gone = await client.GetAsync($"/api/budgets/{draftId}");
            gone.StatusCode.Should().Be(HttpStatusCode.NotFound);
        }
        finally
        {
            await DeleteFinanceDataAsync(_fixture.TenantId);
        }
    }

    [RequiresPostgres]
    public async Task BankAccountFlow_CreateUpdateDeactivateActivateDelete_OverHttp()
    {
        using var client = AuthenticatedClient();

        try
        {
            var created = await client.PostAsJsonAsync("/api/bank-accounts", new
            {
                bankName = "HDFC Bank",
                accountNumberMasked = "****1234",
                ifsc = "HDFC0001234",
            });
            created.StatusCode.Should().Be(HttpStatusCode.Created);
            var createdBody = await created.Content.ReadFromJsonAsync<JsonElement>();
            var accountId = createdBody.GetProperty("id").GetGuid();
            createdBody.GetProperty("status").GetString().Should().Be("ACTIVE");

            var updated = await client.PutAsJsonAsync($"/api/bank-accounts/{accountId}", new
            {
                bankName = "SBI",
                accountNumberMasked = "****5678",
                ifsc = (string?)null,
            });
            updated.StatusCode.Should().Be(HttpStatusCode.OK);
            var updatedBody = await updated.Content.ReadFromJsonAsync<JsonElement>();
            updatedBody.GetProperty("bankName").GetString().Should().Be("SBI");

            var deactivated = await client.PostAsync(
                $"/api/bank-accounts/{accountId}/deactivate", null);
            deactivated.StatusCode.Should().Be(HttpStatusCode.OK);

            var activated = await client.PostAsync(
                $"/api/bank-accounts/{accountId}/activate", null);
            activated.StatusCode.Should().Be(HttpStatusCode.OK);

            var deleted = await client.DeleteAsync($"/api/bank-accounts/{accountId}");
            deleted.StatusCode.Should().Be(HttpStatusCode.NoContent);

            var gone = await client.GetAsync($"/api/bank-accounts/{accountId}");
            gone.StatusCode.Should().Be(HttpStatusCode.NotFound);
        }
        finally
        {
            await DeleteFinanceDataAsync(_fixture.TenantId);
        }
    }

    [RequiresPostgres]
    public async Task MarkOverdueFlow_PayablesAndReceivables_OverHttp()
    {
        using var client = AuthenticatedClient();
        var pastDue = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-1)).ToString("yyyy-MM-dd");
        var futureDue = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(5)).ToString("yyyy-MM-dd");

        try
        {
            var pastPayableId = await CreatePayableAsync(client, 100m, pastDue);
            await CreatePayableAsync(client, 200m, futureDue);
            var pastReceivableId = await CreateReceivableAsync(client, 300m, pastDue);
            await CreateReceivableAsync(client, 400m, futureDue);

            var payablesSweep = await client.PostAsync("/api/payables/mark-overdue", null);
            payablesSweep.StatusCode.Should().Be(HttpStatusCode.OK);
            var payablesCount =
                await payablesSweep.Content.ReadFromJsonAsync<int>();
            payablesCount.Should().Be(1);

            var payable = await client.GetAsync($"/api/payables/{pastPayableId}");
            var payableBody = await payable.Content.ReadFromJsonAsync<JsonElement>();
            payableBody.GetProperty("status").GetString().Should().Be("OVERDUE");

            var receivablesSweep = await client.PostAsync("/api/receivables/mark-overdue", null);
            receivablesSweep.StatusCode.Should().Be(HttpStatusCode.OK);
            var receivablesCount =
                await receivablesSweep.Content.ReadFromJsonAsync<int>();
            receivablesCount.Should().Be(1);

            var receivable = await client.GetAsync($"/api/receivables/{pastReceivableId}");
            var receivableBody = await receivable.Content.ReadFromJsonAsync<JsonElement>();
            receivableBody.GetProperty("status").GetString().Should().Be("OVERDUE");
        }
        finally
        {
            await DeleteFinanceDataAsync(_fixture.TenantId);
        }
    }

    // -- helpers ---------------------------------------------------------

    private async Task<Guid> CreateGlAccountAsync(HttpClient client, string code,
        string accountType, Guid? parentId = null)
    {
        var created = await client.PostAsJsonAsync("/api/gl-accounts", new
        {
            code,
            name = "Cash",
            accountType,
            parentId,
        });
        created.StatusCode.Should().Be(HttpStatusCode.Created);
        var body = await created.Content.ReadFromJsonAsync<JsonElement>();
        body.GetProperty("status").GetString().Should().Be("ACTIVE");
        return body.GetProperty("id").GetGuid();
    }

    private async Task<Guid> CreateJournalEntryAsync(HttpClient client, string entryNumber,
        string? idempotencyKey, Guid? sourceId = null, string? narration = null)
    {
        var created = await client.PostAsJsonAsync("/api/journal-entries", new
        {
            entryNumber,
            entryDate = "2026-12-04",
            sourceType = "MANUAL",
            sourceId = sourceId ?? Guid.NewGuid(),
            narration,
            idempotencyKey,
        });
        created.StatusCode.Should().Be(HttpStatusCode.Created);
        var body = await created.Content.ReadFromJsonAsync<JsonElement>();
        body.GetProperty("status").GetString().Should().Be("DRAFT");
        return body.GetProperty("id").GetGuid();
    }

    private async Task AddJournalLineAsync(HttpClient client, Guid entryId, Guid accountId,
        decimal debit, decimal credit)
    {
        var added = await client.PostAsJsonAsync($"/api/journal-entries/{entryId}/lines", new
        {
            glAccountId = accountId,
            debit,
            credit,
        });
        added.StatusCode.Should().Be(HttpStatusCode.Created);
    }

    private async Task<Guid> CreatePayableAsync(HttpClient client, decimal amount, string dueDate)
    {
        var created = await client.PostAsJsonAsync("/api/payables", new
        {
            supplierId = Guid.NewGuid(),
            invoiceId = Guid.NewGuid(),
            amount,
            dueDate,
        });
        created.StatusCode.Should().Be(HttpStatusCode.Created);
        var body = await created.Content.ReadFromJsonAsync<JsonElement>();
        body.GetProperty("status").GetString().Should().Be("OPEN");
        return body.GetProperty("id").GetGuid();
    }

    private async Task<Guid> CreateReceivableAsync(HttpClient client, decimal amount, string dueDate)
    {
        var created = await client.PostAsJsonAsync("/api/receivables", new
        {
            b2bCustomerId = Guid.NewGuid(),
            orderId = Guid.NewGuid(),
            amount,
            dueDate,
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
                "Bearer", CreateAccessToken("finance.read", "finance.write"));
        return client;
    }

    /// <summary>
    /// Mints a platform JWT the way Identity's JwtTokenService does
    /// (HMAC-SHA256, sub + tenant_id + email + repeated perm claims),
    /// signed with the test key the factory configures the Api to
    /// validate. Finance never mints tokens in production — this is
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

    private static async Task DeleteFinanceDataAsync(Guid tenantId)
    {
        var connectionString = Environment.GetEnvironmentVariable("FINANCE_TEST_CONNECTION");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return;
        }

        try
        {
            using var connection = new NpgsqlConnection(connectionString);
            await connection.OpenAsync();

            // FK-safe order: children first, parents last. GL accounts go
            // in two passes (children, then parents) because the
            // self-referencing parent_id is Restrict.
            string[] tables =
            {
                "payments",
                "journal_lines",
                "journal_entries",
                "payables",
                "receivables",
                "settlements",
                "bank_accounts",
                "budgets",
                "gl_accounts",
                "outbox_events",
                "inbox_events",
            };

            foreach (var table in tables)
            {
                try
                {
                    if (table == "gl_accounts")
                    {
                        using var children = new NpgsqlCommand(
                            "DELETE FROM finance.gl_accounts " +
                            "WHERE tenant_id = @t AND parent_id IS NOT NULL", connection);
                        children.Parameters.AddWithValue("t", tenantId);
                        await children.ExecuteNonQueryAsync();
                    }

                    using var command = new NpgsqlCommand(
                        $"DELETE FROM finance.{table} WHERE tenant_id = @t", connection);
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

    private sealed class FinanceApiFactory : WebApplicationFactory<Program>
    {
        private readonly TestFixture _fixture;

        public FinanceApiFactory(TestFixture fixture)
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
                    Environment.GetEnvironmentVariable("FINANCE_TEST_CONNECTION");
                if (!string.IsNullOrWhiteSpace(connectionString))
                {
                    overrides["ConnectionStrings:Finance"] = connectionString;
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
                    ["ConnectionStrings:Finance"] =
                        "Host=127.0.0.1;Port=1;Database=anaya_finance;Username=postgres;Password=<redacted>",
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
