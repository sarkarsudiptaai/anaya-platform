using System.Linq.Expressions;
using Anaya.Integration.Application;
using Anaya.Integration.Application.Commands.ExportJobs;
using Anaya.Integration.Application.Commands.ExternalSystems;
using Anaya.Integration.Application.Commands.ImportJobs;
using Anaya.Integration.Application.Commands.IntegrationConfigs;
using Anaya.Integration.Application.Commands.WebhookDeliveries;
using Anaya.Integration.Application.Commands.Webhooks;
using Anaya.Integration.Application.Queries.ExportJobs;
using Anaya.Integration.Application.Queries.ExternalSystems;
using Anaya.Integration.Application.Queries.ImportJobs;
using Anaya.Integration.Application.Queries.IntegrationConfigs;
using Anaya.Integration.Application.Queries.WebhookDeliveries;
using Anaya.Integration.Application.Queries.Webhooks;
using Anaya.Integration.Application.Repositories;
using Anaya.Integration.Domain;
using Anaya.Integration.Infrastructure.Services;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using Xunit;

namespace Anaya.Integration.Tests;

/// <summary>
/// Handler tests for the Integration service, against hand-written in-memory
/// fake repositories — no Moq, no database. The ValidationBehavior pipeline
/// is NOT exercised here (see ValidatorTests); these tests prove handler
/// logic: the external-system lifecycle (ACTIVE ⇄ INACTIVE; code and
/// system type never change; code unique per tenant, 409 on a duplicate,
/// with a 23505 race fallback in the handler; delete only while nothing
/// references the system, 409 otherwise), the integration config (key
/// unique per system per tenant, 409 on a duplicate; value is caller-owned
/// text, a secret reference for secrets, never a raw secret; no outbox
/// event — configuration is read from the API, not followed through
/// events), the webhook subscription (only REGISTERS the subscription —
/// the actual HTTP dispatch is a swappable interface, log-only default,
/// placeholder; delete only while no delivery has ever been recorded,
/// 409 otherwise), the webhook delivery (PENDING → DELIVERED or FAILED,
/// both terminal — a retry is a NEW delivery row, never a re-send of this
/// one; the outcome is RECORDED here, as reported by whatever runs the
/// dispatch — this service does not dispatch), the import job (PENDING →
/// RUNNING → COMPLETED, or PENDING/RUNNING → FAILED; progress only while
/// RUNNING; creation emits nothing — starting is the business event) and
/// the export job (same lifecycle; completing requires a file location),
/// and that every outbox write forwards the entity's real id (the Catalog
/// v1 Guid.Empty bug must not recur).
///
/// VERIFIED handler surface (read from Anaya.Integration.Application on
/// 2026-12-04 — commands wrap *Request records; handlers take aggregate
/// repository interfaces, never DbSets):
///   Commands (25): Create/Update/Activate/Deactivate/DeleteExternalSystem,
///     Create/Update/DeleteIntegrationConfig,
///     Create/Update/Activate/Deactivate/DeleteWebhook,
///     Record/MarkDelivered/MarkFailedWebhookDelivery,
///     Create/Start/UpdateProgress/Complete/FailImportJob,
///     Create/Start/Complete/FailExportJob.
///   Queries (12): Get/List for all six aggregates, with the filters the
///     controllers pass (systems by type / status; configs by system / key;
///     webhooks by system / event type / status; deliveries by webhook /
///     status; import jobs by source / entity type / status; export jobs by
///     entity type / status).
///   Consumers (0): Integration publishes only — no inbound event is
///     consumed (there is no Consumers folder; a consumer would need a
///     vendor behaviour to implement, and external integrations stay as
///     placeholders). IInboxStore exists only because Infrastructure's
///     EfInboxStore implements it (the Warehouse lesson); the DB tests
///     still prove it records exactly once.
///   Outbox events (11, Shared.Contracts): ExternalSystemRegistered
///     (aggregate "ExternalSystem"), WebhookRegistered (aggregate
///     "Webhook"), WebhookDeliveryRecorded / WebhookDeliveryDelivered /
///     WebhookDeliveryFailed (aggregate "WebhookDelivery"),
///     ImportJobStarted / ImportJobCompleted / ImportJobFailed (aggregate
///     "ImportJob"), ExportJobStarted / ExportJobCompleted /
///     ExportJobFailed (aggregate "ExportJob"). No event on any update,
///     activate/deactivate, delete, progress recording, or on creating an
///     import/export job — those are working state, or the job starting
///     is the business event.
///   No idempotency keys anywhere in this service: no create carries one,
///     so there is no replay path and no IsReplay fact (unlike Finance's
///     CreateJournalEntry). A second system with the same code, or a
///     second config with the same key for the same system, is a 409,
///     not a replay (with a 23505 race fallback in the handler — the
///     fallback cannot be exercised by the in-memory fakes, which never
///     throw DbUpdateException, so it is not asserted here).
///   One in-memory-only caveat, documented where it bites: the fake unit
///     of work has no transaction, so a handler that mutates entities and
///     then fails leaves the mutations in memory. No Integration handler
///     mutates before its failure check, so no test asserts entity state
///     after a failed command — it asserts the failure result instead.
///     A second in-memory difference, handled by the fakes (see
///     <see cref="InMemoryRepository{T}"/>): EF Core queries do not see
///     entities added but not yet saved. The fake therefore stages added
///     entities until SaveChangesAsync, exactly like EF.
///   Webhook dispatch is a placeholder: no handler takes an
///     IWebhookDispatcher, and the log-only default is tested directly
///     below — it logs the would-be dispatch and reports it as not
///     delivered, and it never opens an HTTP connection.
/// </summary>
public sealed class HandlerTests
{
    // ------------------------------------------------------------------
    // External systems.
    // ------------------------------------------------------------------

    [Fact]
    public async Task CreateExternalSystem_Succeeds_EmitsExternalSystemRegistered_WithRealId()
    {
        var world = new World();

        var result = await world.CreateExternalSystemHandler().Handle(
            new CreateExternalSystemCommand(new CreateExternalSystemRequest(
                "PAY-GW", "Payment Gateway", "PAYMENT", "https://pay.example.com")),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Code.Should().Be("PAY-GW");
        result.Value.Name.Should().Be("Payment Gateway");
        result.Value.SystemType.Should().Be("PAYMENT");
        result.Value.BaseUrl.Should().Be("https://pay.example.com");
        result.Value.Status.Should().Be(ExternalSystem.Active);
        world.Systems.Items.Should().ContainSingle();
        world.Outbox.Written.Should().ContainSingle();
        var (aggregateType, aggregateId, eventType, payload) = world.Outbox.Written[0];
        aggregateType.Should().Be("ExternalSystem");
        aggregateId.Should().Be(result.Value.Id);
        aggregateId.Should().NotBe(Guid.Empty);
        eventType.Should().Be(nameof(ExternalSystemRegistered));
        var evt = (ExternalSystemRegistered)payload;
        evt.ExternalSystemId.Should().Be(result.Value.Id);
        evt.Code.Should().Be("PAY-GW");
        evt.SystemType.Should().Be("PAYMENT");
    }

    [Fact]
    public async Task CreateExternalSystem_DuplicateCode_ReturnsConflict()
    {
        var world = new World();
        world.SeedSystem("PAY-GW", "PAYMENT");

        var result = await world.CreateExternalSystemHandler().Handle(
            new CreateExternalSystemCommand(new CreateExternalSystemRequest(
                "PAY-GW", "Another Gateway", "PAYMENT", null)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("conflict");
        world.Systems.Items.Should().ContainSingle();
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task CreateExternalSystem_InvalidSystemType_Fails()
    {
        var world = new World();

        var result = await world.CreateExternalSystemHandler().Handle(
            new CreateExternalSystemCommand(new CreateExternalSystemRequest(
                "ERP-1", "ERP", "ERP", null)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        world.Systems.Items.Should().BeEmpty();
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task CreateExternalSystem_BadBaseUrl_Fails()
    {
        var world = new World();

        var result = await world.CreateExternalSystemHandler().Handle(
            new CreateExternalSystemCommand(new CreateExternalSystemRequest(
                "PAY-GW", "Payment Gateway", "PAYMENT", "ftp://pay.example.com")),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task GetExternalSystemById_Succeeds()
    {
        var world = new World();
        var system = world.SeedSystem("PAY-GW", "PAYMENT");

        var result = await world.GetExternalSystemByIdHandler().Handle(
            new GetExternalSystemByIdQuery(system.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Code.Should().Be("PAY-GW");
    }

    [Fact]
    public async Task GetExternalSystemById_UnknownId_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.GetExternalSystemByIdHandler().Handle(
            new GetExternalSystemByIdQuery(Guid.NewGuid()), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task ListExternalSystems_FiltersBySystemTypeAndStatus()
    {
        var world = new World();
        world.SeedSystem("PAY-GW", "PAYMENT");
        var inactive = world.SeedSystem("BANK-1", "BANK");
        inactive.Deactivate();
        world.SeedSystem("PAY-2", "PAYMENT");

        var byType = await world.ListExternalSystemsHandler().Handle(
            new ListExternalSystemsQuery(new PaginationParams(1, 20), "PAYMENT", null),
            CancellationToken.None);
        byType.IsSuccess.Should().BeTrue();
        byType.Value!.Total.Should().Be(2);

        var byStatus = await world.ListExternalSystemsHandler().Handle(
            new ListExternalSystemsQuery(new PaginationParams(1, 20), null, "INACTIVE"),
            CancellationToken.None);
        byStatus.Value!.Total.Should().Be(1);
        byStatus.Value.Items[0].Id.Should().Be(inactive.Id);
    }

    [Fact]
    public async Task UpdateExternalSystem_Succeeds_NoOutboxEvent()
    {
        var world = new World();
        var system = world.SeedSystem("PAY-GW", "PAYMENT");

        var result = await world.UpdateExternalSystemHandler().Handle(
            new UpdateExternalSystemCommand(system.Id,
                new UpdateExternalSystemRequest("Renamed Gateway", "https://pay2.example.com")),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Name.Should().Be("Renamed Gateway");
        result.Value.BaseUrl.Should().Be("https://pay2.example.com");
        result.Value.Code.Should().Be("PAY-GW");
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task UpdateExternalSystem_UnknownId_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.UpdateExternalSystemHandler().Handle(
            new UpdateExternalSystemCommand(Guid.NewGuid(),
                new UpdateExternalSystemRequest("Name", null)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task ActivateExternalSystem_Succeeds_NoOutboxEvent()
    {
        var world = new World();
        var system = world.SeedSystem("PAY-GW", "PAYMENT");
        system.Deactivate();

        var result = await world.ActivateExternalSystemHandler().Handle(
            new ActivateExternalSystemCommand(system.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(ExternalSystem.Active);
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task ActivateExternalSystem_FromActive_Fails()
    {
        var world = new World();
        var system = world.SeedSystem("PAY-GW", "PAYMENT");

        var result = await world.ActivateExternalSystemHandler().Handle(
            new ActivateExternalSystemCommand(system.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task DeactivateExternalSystem_Succeeds_NoOutboxEvent()
    {
        var world = new World();
        var system = world.SeedSystem("PAY-GW", "PAYMENT");

        var result = await world.DeactivateExternalSystemHandler().Handle(
            new DeactivateExternalSystemCommand(system.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(ExternalSystem.Inactive);
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task DeactivateExternalSystem_FromInactive_Fails()
    {
        var world = new World();
        var system = world.SeedSystem("PAY-GW", "PAYMENT");
        system.Deactivate();

        var result = await world.DeactivateExternalSystemHandler().Handle(
            new DeactivateExternalSystemCommand(system.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task DeleteExternalSystem_Succeeds_NoOutboxEvent()
    {
        var world = new World();
        var system = world.SeedSystem("PAY-GW", "PAYMENT");

        var result = await world.DeleteExternalSystemHandler().Handle(
            new DeleteExternalSystemCommand(system.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        world.Systems.Items.Should().BeEmpty();
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task DeleteExternalSystem_WithConfigs_ReturnsConflict()
    {
        var world = new World();
        var system = world.SeedSystem("PAY-GW", "PAYMENT");
        world.SeedConfig(system.Id, "api.key");

        var result = await world.DeleteExternalSystemHandler().Handle(
            new DeleteExternalSystemCommand(system.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("conflict");
        world.Systems.Items.Should().ContainSingle();
    }

    [Fact]
    public async Task DeleteExternalSystem_WithWebhooks_ReturnsConflict()
    {
        var world = new World();
        var system = world.SeedSystem("PAY-GW", "PAYMENT");
        world.SeedWebhook(system.Id, "PosSaleCompleted");

        var result = await world.DeleteExternalSystemHandler().Handle(
            new DeleteExternalSystemCommand(system.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("conflict");
        world.Systems.Items.Should().ContainSingle();
    }

    [Fact]
    public async Task DeleteExternalSystem_UnknownId_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.DeleteExternalSystemHandler().Handle(
            new DeleteExternalSystemCommand(Guid.NewGuid()), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    // ------------------------------------------------------------------
    // Integration configs.
    // ------------------------------------------------------------------

    [Fact]
    public async Task CreateIntegrationConfig_Succeeds_NoOutboxEvent()
    {
        var world = new World();
        var system = world.SeedSystem("PAY-GW", "PAYMENT");

        var result = await world.CreateIntegrationConfigHandler().Handle(
            new CreateIntegrationConfigCommand(new CreateIntegrationConfigRequest(
                system.Id, "api.key", "vault://pay/api-key", true)),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.ExternalSystemId.Should().Be(system.Id);
        result.Value.ConfigKey.Should().Be("api.key");
        result.Value.ConfigValue.Should().Be("vault://pay/api-key");
        result.Value.IsSecret.Should().BeTrue();
        world.Configs.Items.Should().ContainSingle();
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task CreateIntegrationConfig_UnknownSystem_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.CreateIntegrationConfigHandler().Handle(
            new CreateIntegrationConfigCommand(new CreateIntegrationConfigRequest(
                Guid.NewGuid(), "api.key", "v", false)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
        world.Configs.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task CreateIntegrationConfig_DuplicateKey_ReturnsConflict()
    {
        var world = new World();
        var system = world.SeedSystem("PAY-GW", "PAYMENT");
        world.SeedConfig(system.Id, "api.key");

        var result = await world.CreateIntegrationConfigHandler().Handle(
            new CreateIntegrationConfigCommand(new CreateIntegrationConfigRequest(
                system.Id, "api.key", "other", false)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("conflict");
        world.Configs.Items.Should().ContainSingle();
    }

    [Fact]
    public async Task CreateIntegrationConfig_EmptyKey_Fails()
    {
        var world = new World();
        var system = world.SeedSystem("PAY-GW", "PAYMENT");

        var result = await world.CreateIntegrationConfigHandler().Handle(
            new CreateIntegrationConfigCommand(new CreateIntegrationConfigRequest(
                system.Id, "", "v", false)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        world.Configs.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task GetIntegrationConfigById_Succeeds()
    {
        var world = new World();
        var system = world.SeedSystem("PAY-GW", "PAYMENT");
        var config = world.SeedConfig(system.Id, "api.key");

        var result = await world.GetIntegrationConfigByIdHandler().Handle(
            new GetIntegrationConfigByIdQuery(config.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.ConfigKey.Should().Be("api.key");
    }

    [Fact]
    public async Task GetIntegrationConfigById_UnknownId_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.GetIntegrationConfigByIdHandler().Handle(
            new GetIntegrationConfigByIdQuery(Guid.NewGuid()), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task ListIntegrationConfigs_FiltersBySystemAndKey()
    {
        var world = new World();
        var first = world.SeedSystem("PAY-GW", "PAYMENT");
        var second = world.SeedSystem("BANK-1", "BANK");
        world.SeedConfig(first.Id, "api.key");
        world.SeedConfig(first.Id, "timeout");
        world.SeedConfig(second.Id, "api.key");

        var bySystem = await world.ListIntegrationConfigsHandler().Handle(
            new ListIntegrationConfigsQuery(new PaginationParams(1, 20), first.Id, null),
            CancellationToken.None);
        bySystem.Value!.Total.Should().Be(2);

        var byKey = await world.ListIntegrationConfigsHandler().Handle(
            new ListIntegrationConfigsQuery(new PaginationParams(1, 20), null, "api.key"),
            CancellationToken.None);
        byKey.Value!.Total.Should().Be(2);
    }

    [Fact]
    public async Task UpdateIntegrationConfig_Succeeds_NoOutboxEvent()
    {
        var world = new World();
        var system = world.SeedSystem("PAY-GW", "PAYMENT");
        var config = world.SeedConfig(system.Id, "api.key");

        var result = await world.UpdateIntegrationConfigHandler().Handle(
            new UpdateIntegrationConfigCommand(config.Id,
                new UpdateIntegrationConfigRequest("vault://pay/api-key-v2", true)),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.ConfigValue.Should().Be("vault://pay/api-key-v2");
        result.Value.IsSecret.Should().BeTrue();
        result.Value.ConfigKey.Should().Be("api.key");
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task UpdateIntegrationConfig_UnknownId_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.UpdateIntegrationConfigHandler().Handle(
            new UpdateIntegrationConfigCommand(Guid.NewGuid(),
                new UpdateIntegrationConfigRequest("v", false)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task DeleteIntegrationConfig_Succeeds_NoOutboxEvent()
    {
        var world = new World();
        var system = world.SeedSystem("PAY-GW", "PAYMENT");
        var config = world.SeedConfig(system.Id, "api.key");

        var result = await world.DeleteIntegrationConfigHandler().Handle(
            new DeleteIntegrationConfigCommand(config.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        world.Configs.Items.Should().BeEmpty();
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task DeleteIntegrationConfig_UnknownId_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.DeleteIntegrationConfigHandler().Handle(
            new DeleteIntegrationConfigCommand(Guid.NewGuid()), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    // ------------------------------------------------------------------
    // Webhooks.
    // ------------------------------------------------------------------

    [Fact]
    public async Task CreateWebhook_Succeeds_EmitsWebhookRegistered_WithRealId()
    {
        var world = new World();
        var system = world.SeedSystem("PAY-GW", "PAYMENT");

        var result = await world.CreateWebhookHandler().Handle(
            new CreateWebhookCommand(new CreateWebhookRequest(
                system.Id, "PosSaleCompleted", "https://pay.example.com/hook")),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.ExternalSystemId.Should().Be(system.Id);
        result.Value.EventType.Should().Be("PosSaleCompleted");
        result.Value.TargetUrl.Should().Be("https://pay.example.com/hook");
        result.Value.Status.Should().Be(Webhook.Active);
        world.Webhooks.Items.Should().ContainSingle();
        world.Outbox.Written.Should().ContainSingle();
        var (aggregateType, aggregateId, eventType, payload) = world.Outbox.Written[0];
        aggregateType.Should().Be("Webhook");
        aggregateId.Should().Be(result.Value.Id);
        aggregateId.Should().NotBe(Guid.Empty);
        eventType.Should().Be(nameof(WebhookRegistered));
        var evt = (WebhookRegistered)payload;
        evt.WebhookId.Should().Be(result.Value.Id);
        evt.ExternalSystemId.Should().Be(system.Id);
        evt.EventType.Should().Be("PosSaleCompleted");
    }

    [Fact]
    public async Task CreateWebhook_UnknownSystem_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.CreateWebhookHandler().Handle(
            new CreateWebhookCommand(new CreateWebhookRequest(
                Guid.NewGuid(), "PosSaleCompleted", "https://pay.example.com/hook")),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
        world.Webhooks.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task CreateWebhook_BadTargetUrl_Fails()
    {
        var world = new World();
        var system = world.SeedSystem("PAY-GW", "PAYMENT");

        var result = await world.CreateWebhookHandler().Handle(
            new CreateWebhookCommand(new CreateWebhookRequest(
                system.Id, "PosSaleCompleted", "not-a-url")),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task GetWebhookById_Succeeds()
    {
        var world = new World();
        var system = world.SeedSystem("PAY-GW", "PAYMENT");
        var webhook = world.SeedWebhook(system.Id, "PosSaleCompleted");

        var result = await world.GetWebhookByIdHandler().Handle(
            new GetWebhookByIdQuery(webhook.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.EventType.Should().Be("PosSaleCompleted");
    }

    [Fact]
    public async Task GetWebhookById_UnknownId_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.GetWebhookByIdHandler().Handle(
            new GetWebhookByIdQuery(Guid.NewGuid()), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task ListWebhooks_FiltersBySystemEventTypeAndStatus()
    {
        var world = new World();
        var first = world.SeedSystem("PAY-GW", "PAYMENT");
        var second = world.SeedSystem("BANK-1", "BANK");
        world.SeedWebhook(first.Id, "PosSaleCompleted");
        var inactive = world.SeedWebhook(first.Id, "OrderConfirmed");
        inactive.Deactivate();
        world.SeedWebhook(second.Id, "PosSaleCompleted");

        var bySystem = await world.ListWebhooksHandler().Handle(
            new ListWebhooksQuery(new PaginationParams(1, 20), first.Id, null, null),
            CancellationToken.None);
        bySystem.Value!.Total.Should().Be(2);

        var byEvent = await world.ListWebhooksHandler().Handle(
            new ListWebhooksQuery(new PaginationParams(1, 20), null, "PosSaleCompleted", null),
            CancellationToken.None);
        byEvent.Value!.Total.Should().Be(2);

        var byStatus = await world.ListWebhooksHandler().Handle(
            new ListWebhooksQuery(new PaginationParams(1, 20), null, null, "INACTIVE"),
            CancellationToken.None);
        byStatus.Value!.Total.Should().Be(1);
        byStatus.Value.Items[0].Id.Should().Be(inactive.Id);
    }

    [Fact]
    public async Task UpdateWebhook_Succeeds_NoOutboxEvent()
    {
        var world = new World();
        var system = world.SeedSystem("PAY-GW", "PAYMENT");
        var webhook = world.SeedWebhook(system.Id, "PosSaleCompleted");

        var result = await world.UpdateWebhookHandler().Handle(
            new UpdateWebhookCommand(webhook.Id,
                new UpdateWebhookRequest("OrderConfirmed", "https://pay.example.com/hook2")),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.EventType.Should().Be("OrderConfirmed");
        result.Value.TargetUrl.Should().Be("https://pay.example.com/hook2");
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task ActivateWebhook_Succeeds_NoOutboxEvent()
    {
        var world = new World();
        var system = world.SeedSystem("PAY-GW", "PAYMENT");
        var webhook = world.SeedWebhook(system.Id, "PosSaleCompleted");
        webhook.Deactivate();

        var result = await world.ActivateWebhookHandler().Handle(
            new ActivateWebhookCommand(webhook.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(Webhook.Active);
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task ActivateWebhook_FromActive_Fails()
    {
        var world = new World();
        var system = world.SeedSystem("PAY-GW", "PAYMENT");
        var webhook = world.SeedWebhook(system.Id, "PosSaleCompleted");

        var result = await world.ActivateWebhookHandler().Handle(
            new ActivateWebhookCommand(webhook.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task DeactivateWebhook_Succeeds_NoOutboxEvent()
    {
        var world = new World();
        var system = world.SeedSystem("PAY-GW", "PAYMENT");
        var webhook = world.SeedWebhook(system.Id, "PosSaleCompleted");

        var result = await world.DeactivateWebhookHandler().Handle(
            new DeactivateWebhookCommand(webhook.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(Webhook.Inactive);
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task DeactivateWebhook_FromInactive_Fails()
    {
        var world = new World();
        var system = world.SeedSystem("PAY-GW", "PAYMENT");
        var webhook = world.SeedWebhook(system.Id, "PosSaleCompleted");
        webhook.Deactivate();

        var result = await world.DeactivateWebhookHandler().Handle(
            new DeactivateWebhookCommand(webhook.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task DeleteWebhook_Succeeds_NoOutboxEvent()
    {
        var world = new World();
        var system = world.SeedSystem("PAY-GW", "PAYMENT");
        var webhook = world.SeedWebhook(system.Id, "PosSaleCompleted");

        var result = await world.DeleteWebhookHandler().Handle(
            new DeleteWebhookCommand(webhook.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        world.Webhooks.Items.Should().BeEmpty();
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task DeleteWebhook_WithDeliveries_ReturnsConflict()
    {
        var world = new World();
        var system = world.SeedSystem("PAY-GW", "PAYMENT");
        var webhook = world.SeedWebhook(system.Id, "PosSaleCompleted");
        world.SeedDelivery(webhook.Id);

        var result = await world.DeleteWebhookHandler().Handle(
            new DeleteWebhookCommand(webhook.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("conflict");
        world.Webhooks.Items.Should().ContainSingle();
    }

    [Fact]
    public async Task DeleteWebhook_UnknownId_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.DeleteWebhookHandler().Handle(
            new DeleteWebhookCommand(Guid.NewGuid()), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    // ------------------------------------------------------------------
    // Webhook deliveries.
    // ------------------------------------------------------------------

    [Fact]
    public async Task RecordWebhookDelivery_Succeeds_EmitsWebhookDeliveryRecorded_WithRealId()
    {
        var world = new World();
        var system = world.SeedSystem("PAY-GW", "PAYMENT");
        var webhook = world.SeedWebhook(system.Id, "PosSaleCompleted");

        var result = await world.RecordWebhookDeliveryHandler().Handle(
            new RecordWebhookDeliveryCommand(new RecordWebhookDeliveryRequest(
                webhook.Id, "{\"saleId\":\"S-1\"}")),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.WebhookId.Should().Be(webhook.Id);
        result.Value.Payload.Should().Be("{\"saleId\":\"S-1\"}");
        result.Value.Status.Should().Be(WebhookDelivery.Pending);
        result.Value.Attempts.Should().Be(0);
        world.Deliveries.Items.Should().ContainSingle();
        world.Outbox.Written.Should().ContainSingle();
        var (aggregateType, aggregateId, eventType, payload) = world.Outbox.Written[0];
        aggregateType.Should().Be("WebhookDelivery");
        aggregateId.Should().Be(result.Value.Id);
        aggregateId.Should().NotBe(Guid.Empty);
        eventType.Should().Be(nameof(WebhookDeliveryRecorded));
        var evt = (WebhookDeliveryRecorded)payload;
        evt.WebhookDeliveryId.Should().Be(result.Value.Id);
        evt.WebhookId.Should().Be(webhook.Id);
        evt.Status.Should().Be(WebhookDelivery.Pending);
    }

    [Fact]
    public async Task RecordWebhookDelivery_UnknownWebhook_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.RecordWebhookDeliveryHandler().Handle(
            new RecordWebhookDeliveryCommand(new RecordWebhookDeliveryRequest(
                Guid.NewGuid(), "{}")),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
        world.Deliveries.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task RecordWebhookDelivery_NullPayload_DefaultsToEmptyJson()
    {
        var world = new World();
        var system = world.SeedSystem("PAY-GW", "PAYMENT");
        var webhook = world.SeedWebhook(system.Id, "PosSaleCompleted");

        var result = await world.RecordWebhookDeliveryHandler().Handle(
            new RecordWebhookDeliveryCommand(new RecordWebhookDeliveryRequest(
                webhook.Id, null)),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Payload.Should().Be("{}");
    }

    [Fact]
    public async Task MarkWebhookDeliveryDelivered_Succeeds_EmitsWebhookDeliveryDelivered()
    {
        var world = new World();
        var system = world.SeedSystem("PAY-GW", "PAYMENT");
        var webhook = world.SeedWebhook(system.Id, "PosSaleCompleted");
        var delivery = world.SeedDelivery(webhook.Id);

        var result = await world.MarkWebhookDeliveryDeliveredHandler().Handle(
            new MarkWebhookDeliveryDeliveredCommand(delivery.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(WebhookDelivery.Delivered);
        result.Value.Attempts.Should().Be(1);
        result.Value.DeliveredAt.Should().NotBeNull();
        world.Outbox.Written.Should().ContainSingle();
        var (aggregateType, aggregateId, eventType, payload) = world.Outbox.Written[0];
        aggregateType.Should().Be("WebhookDelivery");
        aggregateId.Should().Be(delivery.Id);
        eventType.Should().Be(nameof(WebhookDeliveryDelivered));
        ((WebhookDeliveryDelivered)payload).WebhookDeliveryId.Should().Be(delivery.Id);
    }

    [Fact]
    public async Task MarkWebhookDeliveryDelivered_Twice_Fails()
    {
        var world = new World();
        var system = world.SeedSystem("PAY-GW", "PAYMENT");
        var webhook = world.SeedWebhook(system.Id, "PosSaleCompleted");
        var delivery = world.SeedDelivery(webhook.Id);
        await world.MarkWebhookDeliveryDeliveredHandler().Handle(
            new MarkWebhookDeliveryDeliveredCommand(delivery.Id), CancellationToken.None);

        var result = await world.MarkWebhookDeliveryDeliveredHandler().Handle(
            new MarkWebhookDeliveryDeliveredCommand(delivery.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        world.Outbox.Written.Should().ContainSingle();
    }

    [Fact]
    public async Task MarkWebhookDeliveryDelivered_UnknownId_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.MarkWebhookDeliveryDeliveredHandler().Handle(
            new MarkWebhookDeliveryDeliveredCommand(Guid.NewGuid()), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task MarkWebhookDeliveryFailed_Succeeds_EmitsWebhookDeliveryFailed()
    {
        var world = new World();
        var system = world.SeedSystem("PAY-GW", "PAYMENT");
        var webhook = world.SeedWebhook(system.Id, "PosSaleCompleted");
        var delivery = world.SeedDelivery(webhook.Id);

        var result = await world.MarkWebhookDeliveryFailedHandler().Handle(
            new MarkWebhookDeliveryFailedCommand(delivery.Id,
                new MarkWebhookDeliveryFailedRequest("Connection refused")),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(WebhookDelivery.Failed);
        result.Value.Attempts.Should().Be(1);
        result.Value.LastError.Should().Be("Connection refused");
        world.Outbox.Written.Should().ContainSingle();
        var (aggregateType, aggregateId, eventType, payload) = world.Outbox.Written[0];
        aggregateType.Should().Be("WebhookDelivery");
        aggregateId.Should().Be(delivery.Id);
        eventType.Should().Be(nameof(WebhookDeliveryFailed));
        var evt = (WebhookDeliveryFailed)payload;
        evt.WebhookDeliveryId.Should().Be(delivery.Id);
        evt.LastError.Should().Be("Connection refused");
    }

    [Fact]
    public async Task MarkWebhookDeliveryFailed_Twice_Fails()
    {
        var world = new World();
        var system = world.SeedSystem("PAY-GW", "PAYMENT");
        var webhook = world.SeedWebhook(system.Id, "PosSaleCompleted");
        var delivery = world.SeedDelivery(webhook.Id);
        await world.MarkWebhookDeliveryFailedHandler().Handle(
            new MarkWebhookDeliveryFailedCommand(delivery.Id,
                new MarkWebhookDeliveryFailedRequest("First failure")),
            CancellationToken.None);

        var result = await world.MarkWebhookDeliveryFailedHandler().Handle(
            new MarkWebhookDeliveryFailedCommand(delivery.Id,
                new MarkWebhookDeliveryFailedRequest("Second failure")),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        world.Outbox.Written.Should().ContainSingle();
        delivery.LastError.Should().Be("First failure");
    }

    [Fact]
    public async Task GetWebhookDeliveryById_Succeeds()
    {
        var world = new World();
        var system = world.SeedSystem("PAY-GW", "PAYMENT");
        var webhook = world.SeedWebhook(system.Id, "PosSaleCompleted");
        var delivery = world.SeedDelivery(webhook.Id);

        var result = await world.GetWebhookDeliveryByIdHandler().Handle(
            new GetWebhookDeliveryByIdQuery(delivery.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.WebhookId.Should().Be(webhook.Id);
    }

    [Fact]
    public async Task ListWebhookDeliveries_FiltersByWebhookAndStatus()
    {
        var world = new World();
        var system = world.SeedSystem("PAY-GW", "PAYMENT");
        var first = world.SeedWebhook(system.Id, "PosSaleCompleted");
        var second = world.SeedWebhook(system.Id, "OrderConfirmed");
        var delivered = world.SeedDelivery(first.Id);
        delivered.MarkDelivered();
        world.SeedDelivery(first.Id);
        world.SeedDelivery(second.Id);

        var byWebhook = await world.ListWebhookDeliveriesHandler().Handle(
            new ListWebhookDeliveriesQuery(new PaginationParams(1, 20), first.Id, null),
            CancellationToken.None);
        byWebhook.Value!.Total.Should().Be(2);

        var byStatus = await world.ListWebhookDeliveriesHandler().Handle(
            new ListWebhookDeliveriesQuery(new PaginationParams(1, 20), null, "DELIVERED"),
            CancellationToken.None);
        byStatus.Value!.Total.Should().Be(1);
        byStatus.Value.Items[0].Id.Should().Be(delivered.Id);
    }

    // ------------------------------------------------------------------
    // Import jobs.
    // ------------------------------------------------------------------

    [Fact]
    public async Task CreateImportJob_Succeeds_NoOutboxEvent()
    {
        var world = new World();

        var result = await world.CreateImportJobHandler().Handle(
            new CreateImportJobCommand(new CreateImportJobRequest("FILE", "SKU", 100)),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Source.Should().Be("FILE");
        result.Value.EntityType.Should().Be("SKU");
        result.Value.Status.Should().Be(ImportJob.Pending);
        result.Value.TotalRows.Should().Be(100);
        world.ImportJobs.Items.Should().ContainSingle();
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task CreateImportJob_NegativeTotalRows_Fails()
    {
        var world = new World();

        var result = await world.CreateImportJobHandler().Handle(
            new CreateImportJobCommand(new CreateImportJobRequest("FILE", "SKU", -1)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        world.ImportJobs.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task StartImportJob_Succeeds_EmitsImportJobStarted()
    {
        var world = new World();
        var job = world.SeedImportJob("FILE", "SKU", 100);

        var result = await world.StartImportJobHandler().Handle(
            new StartImportJobCommand(job.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(ImportJob.Running);
        world.Outbox.Written.Should().ContainSingle();
        var (aggregateType, aggregateId, eventType, payload) = world.Outbox.Written[0];
        aggregateType.Should().Be("ImportJob");
        aggregateId.Should().Be(job.Id);
        eventType.Should().Be(nameof(ImportJobStarted));
        var evt = (ImportJobStarted)payload;
        evt.ImportJobId.Should().Be(job.Id);
        evt.Source.Should().Be("FILE");
        evt.EntityType.Should().Be("SKU");
    }

    [Fact]
    public async Task StartImportJob_Twice_Fails()
    {
        var world = new World();
        var job = world.SeedImportJob("FILE", "SKU", 0);
        await world.StartImportJobHandler().Handle(
            new StartImportJobCommand(job.Id), CancellationToken.None);

        var result = await world.StartImportJobHandler().Handle(
            new StartImportJobCommand(job.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        world.Outbox.Written.Should().ContainSingle();
    }

    [Fact]
    public async Task UpdateImportJobProgress_Succeeds_NoOutboxEvent()
    {
        var world = new World();
        var job = world.SeedImportJob("FILE", "SKU", 100);
        job.Start();

        var result = await world.UpdateImportJobProgressHandler().Handle(
            new UpdateImportJobProgressCommand(job.Id,
                new UpdateImportJobProgressRequest(80, 5, null)),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.ProcessedRows.Should().Be(80);
        result.Value.FailedRows.Should().Be(5);
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task UpdateImportJobProgress_OverTotal_Fails()
    {
        var world = new World();
        var job = world.SeedImportJob("FILE", "SKU", 10);
        job.Start();

        var result = await world.UpdateImportJobProgressHandler().Handle(
            new UpdateImportJobProgressCommand(job.Id,
                new UpdateImportJobProgressRequest(9, 2, null)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task UpdateImportJobProgress_OnPending_Fails()
    {
        var world = new World();
        var job = world.SeedImportJob("FILE", "SKU", 100);

        var result = await world.UpdateImportJobProgressHandler().Handle(
            new UpdateImportJobProgressCommand(job.Id,
                new UpdateImportJobProgressRequest(1, 0, null)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task CompleteImportJob_Succeeds_EmitsImportJobCompleted()
    {
        var world = new World();
        var job = world.SeedImportJob("FILE", "SKU", 100);
        job.Start();
        job.UpdateProgress(95, 5, null);

        var result = await world.CompleteImportJobHandler().Handle(
            new CompleteImportJobCommand(job.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(ImportJob.Completed);
        world.Outbox.Written.Should().ContainSingle();
        var (aggregateType, aggregateId, eventType, payload) = world.Outbox.Written[0];
        aggregateType.Should().Be("ImportJob");
        aggregateId.Should().Be(job.Id);
        eventType.Should().Be(nameof(ImportJobCompleted));
        var evt = (ImportJobCompleted)payload;
        evt.ProcessedRows.Should().Be(95);
        evt.FailedRows.Should().Be(5);
    }

    [Fact]
    public async Task CompleteImportJob_FromPending_Fails()
    {
        var world = new World();
        var job = world.SeedImportJob("FILE", "SKU", 0);

        var result = await world.CompleteImportJobHandler().Handle(
            new CompleteImportJobCommand(job.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task FailImportJob_FromPending_Succeeds_EmitsImportJobFailed()
    {
        var world = new World();
        var job = world.SeedImportJob("FILE", "SKU", 0);

        var result = await world.FailImportJobHandler().Handle(
            new FailImportJobCommand(job.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(ImportJob.Failed);
        world.Outbox.Written.Should().ContainSingle();
        world.Outbox.Written[0].EventType.Should().Be(nameof(ImportJobFailed));
    }

    [Fact]
    public async Task FailImportJob_FromCompleted_Fails()
    {
        var world = new World();
        var job = world.SeedImportJob("FILE", "SKU", 0);
        job.Start();
        job.Complete();

        var result = await world.FailImportJobHandler().Handle(
            new FailImportJobCommand(job.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task GetImportJobById_Succeeds()
    {
        var world = new World();
        var job = world.SeedImportJob("FILE", "SKU", 0);

        var result = await world.GetImportJobByIdHandler().Handle(
            new GetImportJobByIdQuery(job.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.EntityType.Should().Be("SKU");
    }

    [Fact]
    public async Task GetImportJobById_UnknownId_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.GetImportJobByIdHandler().Handle(
            new GetImportJobByIdQuery(Guid.NewGuid()), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task ListImportJobs_FiltersBySourceEntityTypeAndStatus()
    {
        var world = new World();
        var running = world.SeedImportJob("FILE", "SKU", 0);
        running.Start();
        world.SeedImportJob("API", "SKU", 0);
        world.SeedImportJob("FILE", "CUSTOMER", 0);

        var bySource = await world.ListImportJobsHandler().Handle(
            new ListImportJobsQuery(new PaginationParams(1, 20), "FILE", null, null),
            CancellationToken.None);
        bySource.Value!.Total.Should().Be(2);

        var byEntity = await world.ListImportJobsHandler().Handle(
            new ListImportJobsQuery(new PaginationParams(1, 20), null, "SKU", null),
            CancellationToken.None);
        byEntity.Value!.Total.Should().Be(2);

        var byStatus = await world.ListImportJobsHandler().Handle(
            new ListImportJobsQuery(new PaginationParams(1, 20), null, null, "RUNNING"),
            CancellationToken.None);
        byStatus.Value!.Total.Should().Be(1);
        byStatus.Value.Items[0].Id.Should().Be(running.Id);
    }

    // ------------------------------------------------------------------
    // Export jobs.
    // ------------------------------------------------------------------

    [Fact]
    public async Task CreateExportJob_Succeeds_NoOutboxEvent()
    {
        var world = new World();

        var result = await world.CreateExportJobHandler().Handle(
            new CreateExportJobCommand(new CreateExportJobRequest("SKU")),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.EntityType.Should().Be("SKU");
        result.Value.Status.Should().Be(ExportJob.Pending);
        world.ExportJobs.Items.Should().ContainSingle();
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task CreateExportJob_EmptyEntityType_Fails()
    {
        var world = new World();

        var result = await world.CreateExportJobHandler().Handle(
            new CreateExportJobCommand(new CreateExportJobRequest("")),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        world.ExportJobs.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task StartExportJob_Succeeds_EmitsExportJobStarted()
    {
        var world = new World();
        var job = world.SeedExportJob("SKU");

        var result = await world.StartExportJobHandler().Handle(
            new StartExportJobCommand(job.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(ExportJob.Running);
        world.Outbox.Written.Should().ContainSingle();
        world.Outbox.Written[0].EventType.Should().Be(nameof(ExportJobStarted));
    }

    [Fact]
    public async Task StartExportJob_Twice_Fails()
    {
        var world = new World();
        var job = world.SeedExportJob("SKU");
        await world.StartExportJobHandler().Handle(
            new StartExportJobCommand(job.Id), CancellationToken.None);

        var result = await world.StartExportJobHandler().Handle(
            new StartExportJobCommand(job.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        world.Outbox.Written.Should().ContainSingle();
    }

    [Fact]
    public async Task CompleteExportJob_Succeeds_EmitsExportJobCompleted_WithFileLocation()
    {
        var world = new World();
        var job = world.SeedExportJob("SKU");
        job.Start();

        var result = await world.CompleteExportJobHandler().Handle(
            new CompleteExportJobCommand(job.Id,
                new CompleteExportJobRequest("/exports/sku-2026-12-04.csv")),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(ExportJob.Completed);
        result.Value.FileLocation.Should().Be("/exports/sku-2026-12-04.csv");
        world.Outbox.Written.Should().ContainSingle();
        var (aggregateType, aggregateId, eventType, payload) = world.Outbox.Written[0];
        aggregateType.Should().Be("ExportJob");
        aggregateId.Should().Be(job.Id);
        eventType.Should().Be(nameof(ExportJobCompleted));
        ((ExportJobCompleted)payload).FileLocation.Should().Be("/exports/sku-2026-12-04.csv");
    }

    [Fact]
    public async Task CompleteExportJob_WithoutFileLocation_Fails()
    {
        var world = new World();
        var job = world.SeedExportJob("SKU");
        job.Start();

        var result = await world.CompleteExportJobHandler().Handle(
            new CompleteExportJobCommand(job.Id,
                new CompleteExportJobRequest("")),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        job.Status.Should().Be(ExportJob.Running);
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task CompleteExportJob_FromPending_Fails()
    {
        var world = new World();
        var job = world.SeedExportJob("SKU");

        var result = await world.CompleteExportJobHandler().Handle(
            new CompleteExportJobCommand(job.Id,
                new CompleteExportJobRequest("/exports/sku.csv")),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task FailExportJob_FromRunning_Succeeds_EmitsExportJobFailed()
    {
        var world = new World();
        var job = world.SeedExportJob("SKU");
        job.Start();

        var result = await world.FailExportJobHandler().Handle(
            new FailExportJobCommand(job.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(ExportJob.Failed);
        world.Outbox.Written.Should().ContainSingle();
        world.Outbox.Written[0].EventType.Should().Be(nameof(ExportJobFailed));
    }

    [Fact]
    public async Task FailExportJob_FromCompleted_Fails()
    {
        var world = new World();
        var job = world.SeedExportJob("SKU");
        job.Start();
        job.Complete("/exports/sku.csv");

        var result = await world.FailExportJobHandler().Handle(
            new FailExportJobCommand(job.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task GetExportJobById_Succeeds()
    {
        var world = new World();
        var job = world.SeedExportJob("SKU");

        var result = await world.GetExportJobByIdHandler().Handle(
            new GetExportJobByIdQuery(job.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.EntityType.Should().Be("SKU");
    }

    [Fact]
    public async Task GetExportJobById_UnknownId_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.GetExportJobByIdHandler().Handle(
            new GetExportJobByIdQuery(Guid.NewGuid()), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task ListExportJobs_FiltersByEntityTypeAndStatus()
    {
        var world = new World();
        var running = world.SeedExportJob("SKU");
        running.Start();
        world.SeedExportJob("SKU");
        world.SeedExportJob("CUSTOMER");

        var byEntity = await world.ListExportJobsHandler().Handle(
            new ListExportJobsQuery(new PaginationParams(1, 20), "SKU", null),
            CancellationToken.None);
        byEntity.Value!.Total.Should().Be(2);

        var byStatus = await world.ListExportJobsHandler().Handle(
            new ListExportJobsQuery(new PaginationParams(1, 20), null, "RUNNING"),
            CancellationToken.None);
        byStatus.Value!.Total.Should().Be(1);
        byStatus.Value.Items[0].Id.Should().Be(running.Id);
    }

    // ------------------------------------------------------------------
    // Webhook dispatcher (placeholder).
    // ------------------------------------------------------------------

    [Fact]
    public async Task LogOnlyWebhookDispatcher_Dispatch_LogsAttempt_AndReportsNotDelivered()
    {
        var logger = new CapturingLogger<LogOnlyWebhookDispatcher>();
        var dispatcher = new LogOnlyWebhookDispatcher(logger);
        var webhookId = Guid.NewGuid();

        var result = await dispatcher.DispatchAsync(webhookId,
            "https://pay.example.com/hook", "{\"saleId\":\"S-1\"}");

        result.Delivered.Should().BeFalse();
        result.StatusCode.Should().Be(0);
        result.Error.Should().Contain("Placeholder");
        logger.Messages.Should().ContainSingle();
        logger.Messages[0].Should().Contain(webhookId.ToString());
        logger.Messages[0].Should().Contain("https://pay.example.com/hook");
    }

    [Fact]
    public async Task LogOnlyWebhookDispatcher_Dispatch_MakesNoHttpCall()
    {
        // The dispatcher holds no HttpClient and opens no connection: the
        // call returns the placeholder result immediately, with no HTTP
        // status code at all (StatusCode 0), and the only observable side
        // effect is the log entry. A real dispatch would return Delivered
        // or a 2xx/4xx/5xx status code.
        var logger = new CapturingLogger<LogOnlyWebhookDispatcher>();
        var dispatcher = new LogOnlyWebhookDispatcher(logger);

        var result = await dispatcher.DispatchAsync(Guid.NewGuid(),
            "https://unreachable.example.invalid/hook", "{}");

        result.Delivered.Should().BeFalse();
        result.StatusCode.Should().Be(0);
        result.Error.Should().NotBeNullOrEmpty();
        logger.Messages.Should().ContainSingle();
    }

    // ------------------------------------------------------------------
    // World + fakes.
    // ------------------------------------------------------------------

    private sealed class World
    {
        public FakeDatabase Db { get; } = new();
        public Guid TenantId { get; } = Guid.NewGuid();
        public RecordingOutboxWriter Outbox { get; } = new();
        public FakeUnitOfWork Uow { get; }

        public FakeExternalSystemRepository Systems { get; }
        public FakeIntegrationConfigRepository Configs { get; }
        public FakeWebhookRepository Webhooks { get; }
        public FakeWebhookDeliveryRepository Deliveries { get; }
        public FakeImportJobRepository ImportJobs { get; }
        public FakeExportJobRepository ExportJobs { get; }

        public World()
        {
            Systems = new FakeExternalSystemRepository(Db.Systems);
            Configs = new FakeIntegrationConfigRepository(Db.Configs);
            Webhooks = new FakeWebhookRepository(Db.Webhooks);
            Deliveries = new FakeWebhookDeliveryRepository(Db.Deliveries);
            ImportJobs = new FakeImportJobRepository(Db.ImportJobs);
            ExportJobs = new FakeExportJobRepository(Db.ExportJobs);
            Uow = new FakeUnitOfWork();
            Uow.RegisterFlush(Systems.Flush);
            Uow.RegisterFlush(Configs.Flush);
            Uow.RegisterFlush(Webhooks.Flush);
            Uow.RegisterFlush(Deliveries.Flush);
            Uow.RegisterFlush(ImportJobs.Flush);
            Uow.RegisterFlush(ExportJobs.Flush);
        }

        public ITenantProvider Tenant => new FixedTenantProvider(TenantId);

        // -- seeds ---------------------------------------------------------

        public ExternalSystem SeedSystem(string code, string systemType)
        {
            var system = ExternalSystem.Create(code, code + " Name", systemType, null).Value!;
            Systems.Seed(system);
            return system;
        }

        public IntegrationConfig SeedConfig(Guid systemId, string configKey)
        {
            var config = IntegrationConfig.Create(systemId, configKey, "value", false).Value!;
            Configs.Seed(config);
            return config;
        }

        public Webhook SeedWebhook(Guid systemId, string eventType)
        {
            var webhook = Webhook.Create(systemId, eventType, "https://example.com/hook").Value!;
            Webhooks.Seed(webhook);
            return webhook;
        }

        public WebhookDelivery SeedDelivery(Guid webhookId)
        {
            var delivery = WebhookDelivery.Create(webhookId, "{\"saleId\":\"S-1\"}").Value!;
            Deliveries.Seed(delivery);
            return delivery;
        }

        public ImportJob SeedImportJob(string source, string entityType, int totalRows)
        {
            var job = ImportJob.Create(source, entityType, totalRows).Value!;
            ImportJobs.Seed(job);
            return job;
        }

        public ExportJob SeedExportJob(string entityType)
        {
            var job = ExportJob.Create(entityType).Value!;
            ExportJobs.Seed(job);
            return job;
        }

        // -- handler factories -------------------------------------------

        public CreateExternalSystemCommandHandler CreateExternalSystemHandler() =>
            new(Systems, Uow, Outbox, Tenant);
        public UpdateExternalSystemCommandHandler UpdateExternalSystemHandler() =>
            new(Systems, Uow);
        public ActivateExternalSystemCommandHandler ActivateExternalSystemHandler() =>
            new(Systems, Uow);
        public DeactivateExternalSystemCommandHandler DeactivateExternalSystemHandler() =>
            new(Systems, Uow);
        public DeleteExternalSystemCommandHandler DeleteExternalSystemHandler() =>
            new(Systems, Configs, Webhooks, Uow);
        public GetExternalSystemByIdQueryHandler GetExternalSystemByIdHandler() =>
            new(Systems);
        public ListExternalSystemsQueryHandler ListExternalSystemsHandler() =>
            new(Systems);

        public CreateIntegrationConfigCommandHandler CreateIntegrationConfigHandler() =>
            new(Configs, Systems, Uow);
        public UpdateIntegrationConfigCommandHandler UpdateIntegrationConfigHandler() =>
            new(Configs, Uow);
        public DeleteIntegrationConfigCommandHandler DeleteIntegrationConfigHandler() =>
            new(Configs, Uow);
        public GetIntegrationConfigByIdQueryHandler GetIntegrationConfigByIdHandler() =>
            new(Configs);
        public ListIntegrationConfigsQueryHandler ListIntegrationConfigsHandler() =>
            new(Configs);

        public CreateWebhookCommandHandler CreateWebhookHandler() =>
            new(Webhooks, Systems, Uow, Outbox, Tenant);
        public UpdateWebhookCommandHandler UpdateWebhookHandler() =>
            new(Webhooks, Uow);
        public ActivateWebhookCommandHandler ActivateWebhookHandler() =>
            new(Webhooks, Uow);
        public DeactivateWebhookCommandHandler DeactivateWebhookHandler() =>
            new(Webhooks, Uow);
        public DeleteWebhookCommandHandler DeleteWebhookHandler() =>
            new(Webhooks, Deliveries, Uow);
        public GetWebhookByIdQueryHandler GetWebhookByIdHandler() =>
            new(Webhooks);
        public ListWebhooksQueryHandler ListWebhooksHandler() =>
            new(Webhooks);

        public RecordWebhookDeliveryCommandHandler RecordWebhookDeliveryHandler() =>
            new(Deliveries, Webhooks, Uow, Outbox, Tenant);
        public MarkWebhookDeliveryDeliveredCommandHandler MarkWebhookDeliveryDeliveredHandler() =>
            new(Deliveries, Uow, Outbox, Tenant);
        public MarkWebhookDeliveryFailedCommandHandler MarkWebhookDeliveryFailedHandler() =>
            new(Deliveries, Uow, Outbox, Tenant);
        public GetWebhookDeliveryByIdQueryHandler GetWebhookDeliveryByIdHandler() =>
            new(Deliveries);
        public ListWebhookDeliveriesQueryHandler ListWebhookDeliveriesHandler() =>
            new(Deliveries);

        public CreateImportJobCommandHandler CreateImportJobHandler() =>
            new(ImportJobs, Uow);
        public StartImportJobCommandHandler StartImportJobHandler() =>
            new(ImportJobs, Uow, Outbox, Tenant);
        public UpdateImportJobProgressCommandHandler UpdateImportJobProgressHandler() =>
            new(ImportJobs, Uow);
        public CompleteImportJobCommandHandler CompleteImportJobHandler() =>
            new(ImportJobs, Uow, Outbox, Tenant);
        public FailImportJobCommandHandler FailImportJobHandler() =>
            new(ImportJobs, Uow, Outbox, Tenant);
        public GetImportJobByIdQueryHandler GetImportJobByIdHandler() =>
            new(ImportJobs);
        public ListImportJobsQueryHandler ListImportJobsHandler() =>
            new(ImportJobs);

        public CreateExportJobCommandHandler CreateExportJobHandler() =>
            new(ExportJobs, Uow);
        public StartExportJobCommandHandler StartExportJobHandler() =>
            new(ExportJobs, Uow, Outbox, Tenant);
        public CompleteExportJobCommandHandler CompleteExportJobHandler() =>
            new(ExportJobs, Uow, Outbox, Tenant);
        public FailExportJobCommandHandler FailExportJobHandler() =>
            new(ExportJobs, Uow, Outbox, Tenant);
        public GetExportJobByIdQueryHandler GetExportJobByIdHandler() =>
            new(ExportJobs);
        public ListExportJobsQueryHandler ListExportJobsHandler() =>
            new(ExportJobs);
    }
}

internal sealed class FakeDatabase
{
    public List<ExternalSystem> Systems { get; } = new();
    public List<IntegrationConfig> Configs { get; } = new();
    public List<Webhook> Webhooks { get; } = new();
    public List<WebhookDelivery> Deliveries { get; } = new();
    public List<ImportJob> ImportJobs { get; } = new();
    public List<ExportJob> ExportJobs { get; } = new();
}

/// <summary>
/// Generic in-memory stand-in for <see cref="IRepository{T}"/>.
/// Mirrors the EF behaviour the handlers rely on: Add assigns a Guid id when
/// the entity has none yet (EF Core generates Guid keys on Add), ListAsync
/// filters, orders deterministically (CreatedAt, then Id) and pages.
/// TenantId is NOT stamped here — the DbContext owns stamping in production.
///
/// One deliberate EF behaviour is staged, not immediate: <see cref="Add"/>
/// holds the entity in a pending list until <see cref="Flush"/> (called by
/// the fake unit of work's SaveChangesAsync), because EF Core queries do
/// not see entities added but not yet saved. <see cref="Remove"/> takes
/// effect immediately (EF Core queries exclude Deleted entities), and
/// <see cref="Seed"/> bypasses staging for test seeds.
/// </summary>
internal class InMemoryRepository<T> : IRepository<T> where T : class
{
    private readonly List<T> _store;
    private readonly List<T> _pending = new();

    public InMemoryRepository() : this(new List<T>())
    {
    }

    public InMemoryRepository(List<T> store)
    {
        _store = store;
    }

    public IReadOnlyList<T> Items => _store;

    public void Seed(T entity)
    {
        _store.Add(entity);
    }

    public void Flush()
    {
        foreach (var entity in _pending)
        {
            _store.Add(entity);
        }

        _pending.Clear();
    }

    public Task<T?> GetByIdAsync(Guid id, CancellationToken ct = default)
    {
        var found = _store.FirstOrDefault(e => ReadId(e) == id);
        return Task.FromResult(found);
    }

    public Task<bool> ExistsAsync(
        Expression<Func<T, bool>> predicate, CancellationToken ct = default)
    {
        return Task.FromResult(_store.Any(predicate.Compile()));
    }

    public Task<PagedResult<T>> ListAsync(
        Expression<Func<T, bool>>? predicate, PaginationParams paging,
        CancellationToken ct = default)
    {
        IEnumerable<T> query = _store;
        if (predicate is not null)
        {
            var compiled = predicate.Compile();
            query = query.Where(compiled);
        }

        var ordered = query
            .OrderBy(ReadCreatedAt)
            .ThenBy(ReadId)
            .ToList();
        var page = paging.NormalizedPage;
        var pageSize = paging.NormalizedPageSize;
        var items = ordered.Skip((page - 1) * pageSize).Take(pageSize).ToList();
        return Task.FromResult(new PagedResult<T>(items, page, pageSize, ordered.Count));
    }

    public void Add(T entity)
    {
        if (ReadId(entity) == Guid.Empty)
        {
            WriteId(entity, Guid.NewGuid());
        }

        _pending.Add(entity);
    }

    public void Remove(T entity)
    {
        _store.Remove(entity);
        _pending.Remove(entity);
    }

    private static Guid ReadId(T entity)
    {
        var prop = typeof(T).GetProperty("Id")
            ?? throw new InvalidOperationException($"{typeof(T).Name} has no Id property.");
        return (Guid)prop.GetValue(entity)!;
    }

    private static void WriteId(T entity, Guid id)
    {
        var prop = typeof(T).GetProperty("Id")
            ?? throw new InvalidOperationException($"{typeof(T).Name}.Id has no setter.");
        var setter = prop.GetSetMethod(nonPublic: true)
            ?? throw new InvalidOperationException($"{typeof(T).Name}.Id has no setter.");
        setter.Invoke(entity, new object[] { id });
    }

    private static DateTimeOffset ReadCreatedAt(T entity)
    {
        var prop = typeof(T).GetProperty("CreatedAt");
        return prop is null ? DateTimeOffset.MinValue : (DateTimeOffset)prop.GetValue(entity)!;
    }
}

/// <summary>
/// One fake per aggregate interface: the aggregate interfaces are empty
/// extensions of IRepository&lt;T&gt;, so each fake is just the generic
/// in-memory repository typed to that aggregate's interface.
/// </summary>
internal sealed class FakeExternalSystemRepository : InMemoryRepository<ExternalSystem>,
    IExternalSystemRepository
{
    public FakeExternalSystemRepository(List<ExternalSystem> store) : base(store)
    {
    }
}

internal sealed class FakeIntegrationConfigRepository : InMemoryRepository<IntegrationConfig>,
    IIntegrationConfigRepository
{
    public FakeIntegrationConfigRepository(List<IntegrationConfig> store) : base(store)
    {
    }
}

internal sealed class FakeWebhookRepository : InMemoryRepository<Webhook>,
    IWebhookRepository
{
    public FakeWebhookRepository(List<Webhook> store) : base(store)
    {
    }
}

internal sealed class FakeWebhookDeliveryRepository : InMemoryRepository<WebhookDelivery>,
    IWebhookDeliveryRepository
{
    public FakeWebhookDeliveryRepository(List<WebhookDelivery> store) : base(store)
    {
    }
}

internal sealed class FakeImportJobRepository : InMemoryRepository<ImportJob>,
    IImportJobRepository
{
    public FakeImportJobRepository(List<ImportJob> store) : base(store)
    {
    }
}

internal sealed class FakeExportJobRepository : InMemoryRepository<ExportJob>,
    IExportJobRepository
{
    public FakeExportJobRepository(List<ExportJob> store) : base(store)
    {
    }
}

internal sealed class FakeUnitOfWork : IUnitOfWork
{
    public int SaveChangesCalls { get; private set; }

    private readonly List<Action> _flush = new();

    public void RegisterFlush(Action flush) => _flush.Add(flush);

    public Task<int> SaveChangesAsync(CancellationToken ct = default)
    {
        SaveChangesCalls++;
        foreach (var flush in _flush)
        {
            flush();
        }

        return Task.FromResult(1);
    }
}

internal sealed class RecordingOutboxWriter : IOutboxWriter
{
    public List<(string AggregateType, Guid AggregateId, string EventType, object Payload)> Written { get; } = new();

    public Task AddAsync(
        string aggregateType, Guid aggregateId, string eventType, object payload,
        CancellationToken ct = default)
    {
        Written.Add((aggregateType, aggregateId, eventType, payload));
        return Task.CompletedTask;
    }
}

/// <summary>
/// Captures log entries written by the log-only webhook dispatcher, so the
/// placeholder test can assert the would-be dispatch was recorded in the
/// log — without any HTTP client or network in the loop.
/// </summary>
internal sealed class CapturingLogger<T> : ILogger<T>
{
    public List<string> Messages { get; } = new();

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state,
        Exception? exception, Func<TState, Exception?, string> formatter)
    {
        Messages.Add(formatter(state, exception));
    }
}
