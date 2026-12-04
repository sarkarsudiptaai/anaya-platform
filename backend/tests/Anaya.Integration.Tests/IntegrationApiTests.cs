// Dependency: WebApplicationFactory<Program> needs the Integration API's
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
using Anaya.Integration.Infrastructure;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.IdentityModel.Tokens;
using Npgsql;
using Xunit;

namespace Anaya.Integration.Tests;

/// <summary>
/// End-to-end HTTP tests for the Integration API, running the real application
/// in memory against a real PostgreSQL database. Auth is ENFORCED
/// (blueprint §8: JWT bearer <redacted> a fallback policy requiring an
/// authenticated user on every controller; [AllowAnonymous] only on
/// /health and /health/ready). Tests mint their own platform JWTs with
/// the test signing key — the same key/issuer/audience the Api
/// validates — so no Identity service or Keycloak is needed: Integration
/// only validates Identity's tokens, it never logs anyone in.
///
/// The API is pointed at the test database and the fixture tenant by
/// overriding the app's configuration in memory:
///   ConnectionStrings:Integration = INTEGRATION_TEST_CONNECTION (only when set)
///   Tenancy:DefaultTenantId      = fixture TenantId
///   Jwt:SigningKey/Issuer/Audience/AccessTokenMinutes/RefreshTokenDays
///     = fixed test values (a signing key of 32+ chars, so startup's
///     fail-fast key check passes without depending on appsettings files).
/// Tokens carry a tenant_id claim equal to the fixture tenant id, so the
/// HttpContextTenantProvider stamps every row with it and the fixture
/// cleanup (plus DeleteIntegrationDataAsync below) can remove them. The
/// token's sub claim is a fixed Guid.
///
/// The full-flow test drives the whole Integration lifecycle over HTTP:
/// external system → config → webhook → record delivery → mark delivered
/// → import job → start → progress → complete → export job → start →
/// complete, checking the outbox rows at the end. Recording a delivery
/// does NOT send anything — no live HTTP call is made from this service;
/// the outcome is reported via mark-delivered / mark-failed, and the
/// log-only dispatcher is tested directly in HandlerTests.
/// Separate tests drive the system flow (duplicate code 409, update,
/// delete guards, activate/deactivate wrong-state), the webhook flow
/// (mark delivered twice refused, delete with deliveries refused), the
/// delivery flow (mark failed, a retry is a NEW delivery row), the
/// import/export flow (progress over total refused, export complete
/// without a file location refused), the config flow (duplicate key 409,
/// delete frees the system delete), the unknown-id 404s and the paged
/// list shape.
///
/// VERIFIED endpoint surface (read from Anaya.Integration.Api on 2026-12-04 —
/// controllers declare their own explicit routes):
///   GET  /api/external-systems → 200, body { items, page, pageSize, total }
///        (integration.read)
///   GET  /api/external-systems/{id} → 200 (integration.read)
///   POST /api/external-systems → 201, body is the response DTO (integration.write)
///   PUT  /api/external-systems/{id} → 200 (integration.write)
///   POST /api/external-systems/{id}/activate → 200 (integration.write)
///   POST /api/external-systems/{id}/deactivate → 200 (integration.write)
///   DELETE /api/external-systems/{id} → 204 (integration.write)
///   GET  /api/integration-configs → 200 (integration.read)
///   GET  /api/integration-configs/{id} → 200 (integration.read)
///   POST /api/integration-configs → 201 (integration.write)
///   PUT  /api/integration-configs/{id} → 200 (integration.write)
///   DELETE /api/integration-configs/{id} → 204 (integration.write)
///   GET  /api/webhooks → 200 (integration.read)
///   GET  /api/webhooks/{id} → 200 (integration.read)
///   POST /api/webhooks → 201 (integration.write)
///   PUT  /api/webhooks/{id} → 200 (integration.write)
///   POST /api/webhooks/{id}/activate → 200 (integration.write)
///   POST /api/webhooks/{id}/deactivate → 200 (integration.write)
///   DELETE /api/webhooks/{id} → 204 (integration.write)
///   GET  /api/webhook-deliveries → 200 (integration.read)
///   GET  /api/webhook-deliveries/{id} → 200 (integration.read)
///   POST /api/webhook-deliveries → 201 (integration.write)
///   POST /api/webhook-deliveries/{id}/mark-delivered → 200 (integration.write)
///   POST /api/webhook-deliveries/{id}/mark-failed → 200 (integration.write;
///        body { lastError })
///   GET  /api/import-jobs → 200 (integration.read)
///   GET  /api/import-jobs/{id} → 200 (integration.read)
///   POST /api/import-jobs → 201 (integration.write)
///   POST /api/import-jobs/{id}/start → 200 (integration.write)
///   PUT  /api/import-jobs/{id}/progress → 200 (integration.write)
///   POST /api/import-jobs/{id}/complete → 200 (integration.write)
///   POST /api/import-jobs/{id}/fail → 200 (integration.write)
///   GET  /api/export-jobs → 200 (integration.read)
///   GET  /api/export-jobs/{id} → 200 (integration.read)
///   POST /api/export-jobs → 201 (integration.write)
///   POST /api/export-jobs/{id}/start → 200 (integration.write)
///   POST /api/export-jobs/{id}/complete → 200 (integration.write;
///        body { fileLocation })
///   POST /api/export-jobs/{id}/fail → 200 (integration.write)
///   Status mapping: validation → 400, not_found → 404, conflict → 409,
///   missing/invalid token → 401, authenticated but lacking the
///   permission → 403.
///   Request bodies are the *Request records, camelCase JSON, exactly as
///   the exit-check Swagger flow sends them. External-system code is
///   unique per tenant and config key is unique per system per tenant,
///   so every test uses fresh values per run.
/// Tests that touch data need PostgreSQL — see
/// <see cref="RequiresPostgresAttribute"/> and tests/README.md. The health
/// and anonymous/forbidden tests need no database: auth runs before any
/// handler touches it.
/// </summary>
public sealed class IntegrationApiTests : IClassFixture<TestFixture>, IDisposable
{
    private const string TestSigningKey = "test-signing-key-that-is-long-enough-0123456789";
    private const string TestIssuer = "anaya-test";
    private const string TestAudience = "anaya-test";

    // Fixed acting user: the token sub claim is the acting user's id.
    private static readonly Guid TestUserId = Guid.Parse("11111111-1111-1111-1111-111111111111");

    private readonly TestFixture _fixture;
    private readonly IntegrationApiFactory _factory;

    public IntegrationApiTests(TestFixture fixture)
    {
        _fixture = fixture;
        _factory = new IntegrationApiFactory(fixture);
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
    public async Task Anonymous_ListExternalSystems_Returns401()
    {
        using var client = _factory.CreateClient();

        var response = await client.GetAsync("/api/external-systems");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Anonymous_GetWebhook_Returns401()
    {
        using var client = _factory.CreateClient();

        var response = await client.GetAsync($"/api/webhooks/{Guid.NewGuid()}");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task ReadOnlyToken_CreateExternalSystem_Returns403()
    {
        using var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", CreateAccessToken("integration.read"));

        var response = await client.PostAsJsonAsync("/api/external-systems", new
        {
            code = "PAY-GW",
            name = "Payment Gateway",
            systemType = "PAYMENT",
            baseUrl = (string?)null,
        });

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task CreateExternalSystem_InvalidBody_Returns400()
    {
        using var client = AuthenticatedClient();

        var response = await client.PostAsJsonAsync("/api/external-systems", new
        {
            code = "",
            name = "Payment Gateway",
            systemType = "PAYMENT",
            baseUrl = (string?)null,
        });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [RequiresPostgres]
    public async Task FullFlow_System_Config_Webhook_Delivery_Import_Export_OverHttp()
    {
        using var client = AuthenticatedClient();
        var code = "PAY-" + Guid.NewGuid().ToString("N")[..8];

        try
        {
            // External system → config → webhook.
            var created = await client.PostAsJsonAsync("/api/external-systems", new
            {
                code,
                name = "Payment Gateway",
                systemType = "PAYMENT",
                baseUrl = "https://pay.example.com",
            });
            created.StatusCode.Should().Be(HttpStatusCode.Created);
            var createdBody = await created.Content.ReadFromJsonAsync<JsonElement>();
            createdBody.GetProperty("status").GetString().Should().Be("ACTIVE");
            var systemId = createdBody.GetProperty("id").GetGuid();

            var config = await client.PostAsJsonAsync("/api/integration-configs", new
            {
                externalSystemId = systemId,
                configKey = "api.key",
                configValue = "vault://pay/api-key",
                isSecret = true,
            });
            config.StatusCode.Should().Be(HttpStatusCode.Created);
            var configBody = await config.Content.ReadFromJsonAsync<JsonElement>();
            configBody.GetProperty("isSecret").GetBoolean().Should().BeTrue();

            var webhook = await client.PostAsJsonAsync("/api/webhooks", new
            {
                externalSystemId = systemId,
                eventType = "PosSaleCompleted",
                targetUrl = "https://pay.example.com/hook",
            });
            webhook.StatusCode.Should().Be(HttpStatusCode.Created);
            var webhookBody = await webhook.Content.ReadFromJsonAsync<JsonElement>();
            webhookBody.GetProperty("status").GetString().Should().Be("ACTIVE");
            var webhookId = webhookBody.GetProperty("id").GetGuid();

            // Delivery recorded, then its outcome reported — recording
            // does NOT send anything; no live HTTP call is made here.
            var recorded = await client.PostAsJsonAsync("/api/webhook-deliveries", new
            {
                webhookId,
                payload = "{\"saleId\":\"S-1\"}",
            });
            recorded.StatusCode.Should().Be(HttpStatusCode.Created);
            var recordedBody = await recorded.Content.ReadFromJsonAsync<JsonElement>();
            recordedBody.GetProperty("status").GetString().Should().Be("PENDING");
            recordedBody.GetProperty("attempts").GetInt32().Should().Be(0);
            var deliveryId = recordedBody.GetProperty("id").GetGuid();

            var delivered = await client.PostAsync(
                $"/api/webhook-deliveries/{deliveryId}/mark-delivered", null);
            delivered.StatusCode.Should().Be(HttpStatusCode.OK);
            var deliveredBody = await delivered.Content.ReadFromJsonAsync<JsonElement>();
            deliveredBody.GetProperty("status").GetString().Should().Be("DELIVERED");
            deliveredBody.GetProperty("attempts").GetInt32().Should().Be(1);
            deliveredBody.GetProperty("deliveredAt").ValueKind.Should().NotBe(JsonValueKind.Null);

            // Import job → start → progress → complete.
            var importJob = await client.PostAsJsonAsync("/api/import-jobs", new
            {
                source = "FILE",
                entityType = "SKU",
                totalRows = 100,
            });
            importJob.StatusCode.Should().Be(HttpStatusCode.Created);
            var importBody = await importJob.Content.ReadFromJsonAsync<JsonElement>();
            importBody.GetProperty("status").GetString().Should().Be("PENDING");
            var importJobId = importBody.GetProperty("id").GetGuid();

            var started = await client.PostAsync($"/api/import-jobs/{importJobId}/start", null);
            started.StatusCode.Should().Be(HttpStatusCode.OK);
            var startedBody = await started.Content.ReadFromJsonAsync<JsonElement>();
            startedBody.GetProperty("status").GetString().Should().Be("RUNNING");

            var progress = await client.PutAsJsonAsync($"/api/import-jobs/{importJobId}/progress", new
            {
                processedRows = 95,
                failedRows = 5,
                totalRows = (int?)null,
            });
            progress.StatusCode.Should().Be(HttpStatusCode.OK);
            var progressBody = await progress.Content.ReadFromJsonAsync<JsonElement>();
            progressBody.GetProperty("processedRows").GetInt32().Should().Be(95);
            progressBody.GetProperty("failedRows").GetInt32().Should().Be(5);

            var completed = await client.PostAsync($"/api/import-jobs/{importJobId}/complete", null);
            completed.StatusCode.Should().Be(HttpStatusCode.OK);
            var completedBody = await completed.Content.ReadFromJsonAsync<JsonElement>();
            completedBody.GetProperty("status").GetString().Should().Be("COMPLETED");

            // Export job → start → complete (file location required).
            var exportJob = await client.PostAsJsonAsync("/api/export-jobs", new
            {
                entityType = "SKU",
            });
            exportJob.StatusCode.Should().Be(HttpStatusCode.Created);
            var exportBody = await exportJob.Content.ReadFromJsonAsync<JsonElement>();
            var exportJobId = exportBody.GetProperty("id").GetGuid();

            var exportStarted = await client.PostAsync($"/api/export-jobs/{exportJobId}/start", null);
            exportStarted.StatusCode.Should().Be(HttpStatusCode.OK);

            var exportCompleted = await client.PostAsJsonAsync(
                $"/api/export-jobs/{exportJobId}/complete", new
                {
                    fileLocation = "/exports/sku-2026-12-04.csv",
                });
            exportCompleted.StatusCode.Should().Be(HttpStatusCode.OK);
            var exportCompletedBody = await exportCompleted.Content.ReadFromJsonAsync<JsonElement>();
            exportCompletedBody.GetProperty("status").GetString().Should().Be("COMPLETED");
            exportCompletedBody.GetProperty("fileLocation").GetString().Should().Be("/exports/sku-2026-12-04.csv");

            using var db = _fixture.CreateDbContext();
            var outboxRows = await db.OutboxEvents
                .Where(e => e.TenantId == _fixture.TenantId)
                .ToListAsync();
            outboxRows.Should().Contain(e => e.EventType == "ExternalSystemRegistered");
            outboxRows.Should().Contain(e => e.EventType == "WebhookRegistered");
            outboxRows.Should().Contain(e => e.EventType == "WebhookDeliveryRecorded");
            outboxRows.Should().Contain(e => e.EventType == "WebhookDeliveryDelivered");
            outboxRows.Should().Contain(e => e.EventType == "ImportJobStarted");
            outboxRows.Should().Contain(e => e.EventType == "ImportJobCompleted");
            outboxRows.Should().Contain(e => e.EventType == "ExportJobStarted");
            outboxRows.Should().Contain(e => e.EventType == "ExportJobCompleted");
            outboxRows.Should().OnlyContain(e => e.Status == "PENDING");
        }
        finally
        {
            await DeleteIntegrationDataAsync(_fixture.TenantId);
        }
    }

    [RequiresPostgres]
    public async Task SystemFlow_Duplicate_Update_DeleteGuards_ActivateGuards_OverHttp()
    {
        using var client = AuthenticatedClient();
        var code = "PAY-" + Guid.NewGuid().ToString("N")[..8];

        try
        {
            var created = await client.PostAsJsonAsync("/api/external-systems", new
            {
                code,
                name = "Payment Gateway",
                systemType = "PAYMENT",
                baseUrl = (string?)null,
            });
            created.StatusCode.Should().Be(HttpStatusCode.Created);
            var createdBody = await created.Content.ReadFromJsonAsync<JsonElement>();
            var systemId = createdBody.GetProperty("id").GetGuid();

            var duplicate = await client.PostAsJsonAsync("/api/external-systems", new
            {
                code,
                name = "Another Gateway",
                systemType = "PAYMENT",
                baseUrl = (string?)null,
            });
            duplicate.StatusCode.Should().Be(HttpStatusCode.Conflict);

            var updated = await client.PutAsJsonAsync($"/api/external-systems/{systemId}", new
            {
                name = "Renamed Gateway",
                baseUrl = "https://pay2.example.com",
            });
            updated.StatusCode.Should().Be(HttpStatusCode.OK);
            var updatedBody = await updated.Content.ReadFromJsonAsync<JsonElement>();
            updatedBody.GetProperty("name").GetString().Should().Be("Renamed Gateway");
            updatedBody.GetProperty("code").GetString().Should().Be(code);

            var activateActive = await client.PostAsync($"/api/external-systems/{systemId}/activate", null);
            activateActive.StatusCode.Should().Be(HttpStatusCode.BadRequest);

            var deactivated = await client.PostAsync($"/api/external-systems/{systemId}/deactivate", null);
            deactivated.StatusCode.Should().Be(HttpStatusCode.OK);

            var deactivateAgain = await client.PostAsync($"/api/external-systems/{systemId}/deactivate", null);
            deactivateAgain.StatusCode.Should().Be(HttpStatusCode.BadRequest);

            var config = await client.PostAsJsonAsync("/api/integration-configs", new
            {
                externalSystemId = systemId,
                configKey = "api.key",
                configValue = "vault://pay/api-key",
                isSecret = true,
            });
            config.StatusCode.Should().Be(HttpStatusCode.Created);
            var configBody = await config.Content.ReadFromJsonAsync<JsonElement>();
            var configId = configBody.GetProperty("id").GetGuid();

            var deleteGuarded = await client.DeleteAsync($"/api/external-systems/{systemId}");
            deleteGuarded.StatusCode.Should().Be(HttpStatusCode.Conflict);

            var configDeleted = await client.DeleteAsync($"/api/integration-configs/{configId}");
            configDeleted.StatusCode.Should().Be(HttpStatusCode.NoContent);

            var deleted = await client.DeleteAsync($"/api/external-systems/{systemId}");
            deleted.StatusCode.Should().Be(HttpStatusCode.NoContent);

            var fetched = await client.GetAsync($"/api/external-systems/{systemId}");
            fetched.StatusCode.Should().Be(HttpStatusCode.NotFound);
        }
        finally
        {
            await DeleteIntegrationDataAsync(_fixture.TenantId);
        }
    }

    [RequiresPostgres]
    public async Task WebhookFlow_MarkDeliveredTwice_AndDeleteWithDeliveries_OverHttp()
    {
        using var client = AuthenticatedClient();
        var code = "PAY-" + Guid.NewGuid().ToString("N")[..8];

        try
        {
            var systemId = await CreateSystemAsync(client, code);
            var webhookId = await CreateWebhookAsync(client, systemId);

            var deliveryId = await RecordDeliveryAsync(client, webhookId);

            var delivered = await client.PostAsync(
                $"/api/webhook-deliveries/{deliveryId}/mark-delivered", null);
            delivered.StatusCode.Should().Be(HttpStatusCode.OK);

            var deliveredAgain = await client.PostAsync(
                $"/api/webhook-deliveries/{deliveryId}/mark-delivered", null);
            deliveredAgain.StatusCode.Should().Be(HttpStatusCode.BadRequest);

            var deleteGuarded = await client.DeleteAsync($"/api/webhooks/{webhookId}");
            deleteGuarded.StatusCode.Should().Be(HttpStatusCode.Conflict);
        }
        finally
        {
            await DeleteIntegrationDataAsync(_fixture.TenantId);
        }
    }

    [RequiresPostgres]
    public async Task DeliveryFlow_MarkFailed_AndRetryIsANewRow_OverHttp()
    {
        using var client = AuthenticatedClient();
        var code = "PAY-" + Guid.NewGuid().ToString("N")[..8];

        try
        {
            var systemId = await CreateSystemAsync(client, code);
            var webhookId = await CreateWebhookAsync(client, systemId);

            var firstId = await RecordDeliveryAsync(client, webhookId);
            var failed = await client.PostAsJsonAsync(
                $"/api/webhook-deliveries/{firstId}/mark-failed", new
                {
                    lastError = "Connection refused",
                });
            failed.StatusCode.Should().Be(HttpStatusCode.OK);
            var failedBody = await failed.Content.ReadFromJsonAsync<JsonElement>();
            failedBody.GetProperty("status").GetString().Should().Be("FAILED");
            failedBody.GetProperty("lastError").GetString().Should().Be("Connection refused");
            failedBody.GetProperty("attempts").GetInt32().Should().Be(1);

            // A retry is a NEW delivery row, never a re-send of the failed one.
            var retryId = await RecordDeliveryAsync(client, webhookId);
            retryId.Should().NotBe(firstId);

            var deliveries = await client.GetAsync($"/api/webhook-deliveries?webhookId={webhookId}");
            var deliveriesBody = await deliveries.Content.ReadFromJsonAsync<JsonElement>();
            deliveriesBody.GetProperty("total").GetInt32().Should().Be(2);
        }
        finally
        {
            await DeleteIntegrationDataAsync(_fixture.TenantId);
        }
    }

    [RequiresPostgres]
    public async Task ImportExportFlow_ProgressOverTotal_AndExportWithoutLocation_OverHttp()
    {
        using var client = AuthenticatedClient();

        try
        {
            var importJob = await client.PostAsJsonAsync("/api/import-jobs", new
            {
                source = "FILE",
                entityType = "SKU",
                totalRows = 10,
            });
            importJob.StatusCode.Should().Be(HttpStatusCode.Created);
            var importBody = await importJob.Content.ReadFromJsonAsync<JsonElement>();
            var importJobId = importBody.GetProperty("id").GetGuid();

            var started = await client.PostAsync($"/api/import-jobs/{importJobId}/start", null);
            started.StatusCode.Should().Be(HttpStatusCode.OK);

            var overTotal = await client.PutAsJsonAsync($"/api/import-jobs/{importJobId}/progress", new
            {
                processedRows = 9,
                failedRows = 2,
                totalRows = (int?)null,
            });
            overTotal.StatusCode.Should().Be(HttpStatusCode.BadRequest);

            var failed = await client.PostAsync($"/api/import-jobs/{importJobId}/fail", null);
            failed.StatusCode.Should().Be(HttpStatusCode.OK);
            var failedBody = await failed.Content.ReadFromJsonAsync<JsonElement>();
            failedBody.GetProperty("status").GetString().Should().Be("FAILED");

            var exportJob = await client.PostAsJsonAsync("/api/export-jobs", new
            {
                entityType = "SKU",
            });
            exportJob.StatusCode.Should().Be(HttpStatusCode.Created);
            var exportBody = await exportJob.Content.ReadFromJsonAsync<JsonElement>();
            var exportJobId = exportBody.GetProperty("id").GetGuid();

            var exportStarted = await client.PostAsync($"/api/export-jobs/{exportJobId}/start", null);
            exportStarted.StatusCode.Should().Be(HttpStatusCode.OK);

            var noLocation = await client.PostAsJsonAsync($"/api/export-jobs/{exportJobId}/complete", new
            {
                fileLocation = "",
            });
            noLocation.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        }
        finally
        {
            await DeleteIntegrationDataAsync(_fixture.TenantId);
        }
    }

    [RequiresPostgres]
    public async Task ConfigFlow_DuplicateKey_AndDeleteFreesSystem_OverHttp()
    {
        using var client = AuthenticatedClient();
        var code = "PAY-" + Guid.NewGuid().ToString("N")[..8];

        try
        {
            var systemId = await CreateSystemAsync(client, code);

            var first = await client.PostAsJsonAsync("/api/integration-configs", new
            {
                externalSystemId = systemId,
                configKey = "api.key",
                configValue = "vault://pay/api-key",
                isSecret = true,
            });
            first.StatusCode.Should().Be(HttpStatusCode.Created);
            var firstBody = await first.Content.ReadFromJsonAsync<JsonElement>();
            var configId = firstBody.GetProperty("id").GetGuid();

            var duplicate = await client.PostAsJsonAsync("/api/integration-configs", new
            {
                externalSystemId = systemId,
                configKey = "api.key",
                configValue = "other",
                isSecret = false,
            });
            duplicate.StatusCode.Should().Be(HttpStatusCode.Conflict);

            var listed = await client.GetAsync($"/api/integration-configs?externalSystemId={systemId}");
            var listedBody = await listed.Content.ReadFromJsonAsync<JsonElement>();
            listedBody.GetProperty("total").GetInt32().Should().Be(1);

            var deleted = await client.DeleteAsync($"/api/integration-configs/{configId}");
            deleted.StatusCode.Should().Be(HttpStatusCode.NoContent);

            var systemDeleted = await client.DeleteAsync($"/api/external-systems/{systemId}");
            systemDeleted.StatusCode.Should().Be(HttpStatusCode.NoContent);
        }
        finally
        {
            await DeleteIntegrationDataAsync(_fixture.TenantId);
        }
    }

    [RequiresPostgres]
    public async Task ListEndpoints_Return200_WithPagedShape()
    {
        using var client = AuthenticatedClient();
        var code = "PAY-" + Guid.NewGuid().ToString("N")[..8];

        try
        {
            var systemId = await CreateSystemAsync(client, code);

            var listed = await client.GetAsync("/api/external-systems?page=1&pageSize=20");
            listed.StatusCode.Should().Be(HttpStatusCode.OK);
            var body = await listed.Content.ReadFromJsonAsync<JsonElement>();
            body.GetProperty("total").GetInt32().Should().Be(1);
            body.GetProperty("items").GetArrayLength().Should().Be(1);

            var filtered = await client.GetAsync(
                "/api/external-systems?systemType=BANK&page=1&pageSize=20");
            filtered.StatusCode.Should().Be(HttpStatusCode.OK);
            var filteredBody = await filtered.Content.ReadFromJsonAsync<JsonElement>();
            filteredBody.GetProperty("total").GetInt32().Should().Be(0);

            var configs = await client.GetAsync("/api/integration-configs?page=1&pageSize=20");
            configs.StatusCode.Should().Be(HttpStatusCode.OK);

            var webhooks = await client.GetAsync("/api/webhooks?page=1&pageSize=20");
            webhooks.StatusCode.Should().Be(HttpStatusCode.OK);

            var deliveries = await client.GetAsync("/api/webhook-deliveries?page=1&pageSize=20");
            deliveries.StatusCode.Should().Be(HttpStatusCode.OK);

            var imports = await client.GetAsync("/api/import-jobs?page=1&pageSize=20");
            imports.StatusCode.Should().Be(HttpStatusCode.OK);

            var exports = await client.GetAsync("/api/export-jobs?page=1&pageSize=20");
            exports.StatusCode.Should().Be(HttpStatusCode.OK);
        }
        finally
        {
            await DeleteIntegrationDataAsync(_fixture.TenantId);
        }
    }

    [RequiresPostgres]
    public async Task GetUnknownIds_Return404()
    {
        using var client = AuthenticatedClient();

        var system = await client.GetAsync($"/api/external-systems/{Guid.NewGuid()}");
        system.StatusCode.Should().Be(HttpStatusCode.NotFound);

        var config = await client.GetAsync($"/api/integration-configs/{Guid.NewGuid()}");
        config.StatusCode.Should().Be(HttpStatusCode.NotFound);

        var webhook = await client.GetAsync($"/api/webhooks/{Guid.NewGuid()}");
        webhook.StatusCode.Should().Be(HttpStatusCode.NotFound);

        var delivery = await client.GetAsync($"/api/webhook-deliveries/{Guid.NewGuid()}");
        delivery.StatusCode.Should().Be(HttpStatusCode.NotFound);

        var importJob = await client.GetAsync($"/api/import-jobs/{Guid.NewGuid()}");
        importJob.StatusCode.Should().Be(HttpStatusCode.NotFound);

        var exportJob = await client.GetAsync($"/api/export-jobs/{Guid.NewGuid()}");
        exportJob.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    // -- helpers ---------------------------------------------------------

    private async Task<Guid> CreateSystemAsync(HttpClient client, string code)
    {
        var created = await client.PostAsJsonAsync("/api/external-systems", new
        {
            code,
            name = "Payment Gateway",
            systemType = "PAYMENT",
            baseUrl = (string?)null,
        });
        created.StatusCode.Should().Be(HttpStatusCode.Created);
        var body = await created.Content.ReadFromJsonAsync<JsonElement>();
        body.GetProperty("status").GetString().Should().Be("ACTIVE");
        return body.GetProperty("id").GetGuid();
    }

    private async Task<Guid> CreateWebhookAsync(HttpClient client, Guid systemId)
    {
        var created = await client.PostAsJsonAsync("/api/webhooks", new
        {
            externalSystemId = systemId,
            eventType = "PosSaleCompleted",
            targetUrl = "https://pay.example.com/hook",
        });
        created.StatusCode.Should().Be(HttpStatusCode.Created);
        var body = await created.Content.ReadFromJsonAsync<JsonElement>();
        body.GetProperty("status").GetString().Should().Be("ACTIVE");
        return body.GetProperty("id").GetGuid();
    }

    private async Task<Guid> RecordDeliveryAsync(HttpClient client, Guid webhookId)
    {
        var created = await client.PostAsJsonAsync("/api/webhook-deliveries", new
        {
            webhookId,
            payload = "{\"saleId\":\"S-1\"}",
        });
        created.StatusCode.Should().Be(HttpStatusCode.Created);
        var body = await created.Content.ReadFromJsonAsync<JsonElement>();
        body.GetProperty("status").GetString().Should().Be("PENDING");
        return body.GetProperty("id").GetGuid();
    }

    private HttpClient AuthenticatedClient()
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue(
                "Bearer", CreateAccessToken("integration.read", "integration.write"));
        return client;
    }

    /// <summary>
    /// Mints a platform JWT the way Identity's JwtTokenService does
    /// (HMAC-SHA256, sub + tenant_id + email + repeated perm claims),
    /// signed with the test key the factory configures the Api to
    /// validate. Integration never mints tokens in production — this is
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

    private static async Task DeleteIntegrationDataAsync(Guid tenantId)
    {
        var connectionString = Environment.GetEnvironmentVariable("INTEGRATION_TEST_CONNECTION");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return;
        }

        try
        {
            using var connection = new NpgsqlConnection(connectionString);
            await connection.OpenAsync();

            // Deliveries and configs first: the FKs to webhooks and
            // external systems are Restrict.
            string[] tables =
            {
                "webhook_deliveries",
                "integration_configs",
                "webhooks",
                "external_systems",
                "import_jobs",
                "export_jobs",
                "outbox_events",
                "inbox_events",
            };

            foreach (var table in tables)
            {
                try
                {
                    using var command = new NpgsqlCommand(
                        $"DELETE FROM integration.{table} WHERE tenant_id = @t", connection);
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

    private sealed class IntegrationApiFactory : WebApplicationFactory<Program>
    {
        private readonly TestFixture _fixture;

        public IntegrationApiFactory(TestFixture fixture)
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
                    Environment.GetEnvironmentVariable("INTEGRATION_TEST_CONNECTION");
                if (!string.IsNullOrWhiteSpace(connectionString))
                {
                    overrides["ConnectionStrings:Integration"] = connectionString;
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
                    ["ConnectionStrings:Integration"] =
                        "Host=127.0.0.1;Port=1;Database=anaya_integration;Username=postgres;Password=<redacted>",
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
