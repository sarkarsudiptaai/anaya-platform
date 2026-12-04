using Anaya.Integration.Application;
using Anaya.Integration.Application.Commands.ExportJobs;
using Anaya.Integration.Application.Commands.ExternalSystems;
using Anaya.Integration.Application.Commands.ImportJobs;
using Anaya.Integration.Application.Commands.IntegrationConfigs;
using Anaya.Integration.Application.Commands.WebhookDeliveries;
using Anaya.Integration.Application.Commands.Webhooks;
using Anaya.Integration.Domain;
using Anaya.Integration.Infrastructure;
using Anaya.Integration.Infrastructure.Repositories;
using Anaya.Shared.Kernel;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Anaya.Integration.Tests;

/// <summary>
/// Database-gated tests (skipped unless INTEGRATION_TEST_CONNECTION is set).
/// These prove what the in-memory handler tests cannot: the real EF
/// repositories round-trip through PostgreSQL, the DDL unique constraints
/// (external-system code per tenant; config key per system per tenant) are
/// enforced by the database, the tenant query filter hides other tenants'
/// rows, the three in-service FKs (integration_configs.external_system_id
/// → external_systems.id, webhooks.external_system_id →
/// external_systems.id, webhook_deliveries.webhook_id → webhooks.id, all
/// Restrict) are enforced by the database, and the real <c>EfInboxStore</c>
/// records an event id exactly once — the second recording returns false.
///
/// The schema is sql/16_integration.sql (8 tables, schema "integration"),
/// run by Babi — never by EF migrations. These tests assume it is already
/// applied to the database INTEGRATION_TEST_CONNECTION points at.
/// </summary>
public sealed class IntegrationDbTests : IClassFixture<TestFixture>
{
    private readonly TestFixture _fixture;

    public IntegrationDbTests(TestFixture fixture)
    {
        _fixture = fixture;
    }

    [RequiresPostgres]
    public async Task ExternalSystem_RoundTrips_ThroughRealRepositories_TenantStamped()
    {
        Guid systemId;

        using (var db = _fixture.CreateDbContext())
        {
            var tenant = new FixedTenantProvider(_fixture.TenantId);
            var handler = new CreateExternalSystemCommandHandler(
                new ExternalSystemRepository(db), db,
                new OutboxWriter(db, tenant), tenant);

            var result = await handler.Handle(
                new CreateExternalSystemCommand(new CreateExternalSystemRequest(
                    "PAY-GW", "Payment Gateway", "PAYMENT", "https://pay.example.com")),
                CancellationToken.None);
            result.IsSuccess.Should().BeTrue();
            systemId = result.Value!.Id;
        }

        // A fresh context re-reads from the database: the row exists, the
        // tenant was stamped by SaveChangesAsync, and the outbox row is
        // PENDING with the real aggregate id.
        using (var db = _fixture.CreateDbContext())
        {
            var system = await db.ExternalSystems.FirstOrDefaultAsync(s => s.Id == systemId);
            system.Should().NotBeNull();
            system!.TenantId.Should().Be(_fixture.TenantId);
            system.Code.Should().Be("PAY-GW");
            system.Name.Should().Be("Payment Gateway");
            system.SystemType.Should().Be("PAYMENT");
            system.BaseUrl.Should().Be("https://pay.example.com");
            system.Status.Should().Be(ExternalSystem.Active);
            system.Version.Should().Be(1);

            var outbox = await db.OutboxEvents
                .Where(e => e.AggregateId == systemId)
                .ToListAsync();
            outbox.Should().ContainSingle();
            outbox[0].EventType.Should().Be(nameof(Anaya.Shared.Contracts.ExternalSystemRegistered));
            outbox[0].Status.Should().Be("PENDING");
            outbox[0].TenantId.Should().Be(_fixture.TenantId);
        }
    }

    [RequiresPostgres]
    public async Task FullFlow_RoundTrips_System_Config_Webhook_Delivery_Import_Export()
    {
        Guid systemId;
        Guid configId;
        Guid webhookId;
        Guid deliveryId;
        Guid importJobId;
        Guid exportJobId;

        using (var db = _fixture.CreateDbContext())
        {
            var tenant = new FixedTenantProvider(_fixture.TenantId);
            var outbox = new OutboxWriter(db, tenant);
            var systems = new ExternalSystemRepository(db);
            var configs = new IntegrationConfigRepository(db);
            var webhooks = new WebhookRepository(db);
            var deliveries = new WebhookDeliveryRepository(db);
            var importJobs = new ImportJobRepository(db);
            var exportJobs = new ExportJobRepository(db);

            var system = await new CreateExternalSystemCommandHandler(systems, db, outbox, tenant)
                .Handle(new CreateExternalSystemCommand(new CreateExternalSystemRequest(
                    "PAY-GW", "Payment Gateway", "PAYMENT", "https://pay.example.com")),
                    CancellationToken.None);
            system.IsSuccess.Should().BeTrue();
            systemId = system.Value!.Id;

            var config = await new CreateIntegrationConfigCommandHandler(configs, systems, db)
                .Handle(new CreateIntegrationConfigCommand(new CreateIntegrationConfigRequest(
                    systemId, "api.key", "vault://pay/api-key", true)),
                    CancellationToken.None);
            config.IsSuccess.Should().BeTrue();
            configId = config.Value!.Id;

            var webhook = await new CreateWebhookCommandHandler(webhooks, systems, db, outbox, tenant)
                .Handle(new CreateWebhookCommand(new CreateWebhookRequest(
                    systemId, "PosSaleCompleted", "https://pay.example.com/hook")),
                    CancellationToken.None);
            webhook.IsSuccess.Should().BeTrue();
            webhookId = webhook.Value!.Id;

            var delivery = await new RecordWebhookDeliveryCommandHandler(
                    deliveries, webhooks, db, outbox, tenant)
                .Handle(new RecordWebhookDeliveryCommand(new RecordWebhookDeliveryRequest(
                    webhookId, "{\"saleId\":\"S-1\"}")),
                    CancellationToken.None);
            delivery.IsSuccess.Should().BeTrue();
            deliveryId = delivery.Value!.Id;

            var delivered = await new MarkWebhookDeliveryDeliveredCommandHandler(
                    deliveries, db, outbox, tenant)
                .Handle(new MarkWebhookDeliveryDeliveredCommand(deliveryId),
                    CancellationToken.None);
            delivered.IsSuccess.Should().BeTrue();
            delivered.Value!.Status.Should().Be(WebhookDelivery.Delivered);
            delivered.Value.Attempts.Should().Be(1);
            delivered.Value.DeliveredAt.Should().NotBeNull();

            var importJob = await new CreateImportJobCommandHandler(importJobs, db)
                .Handle(new CreateImportJobCommand(new CreateImportJobRequest(
                    "FILE", "SKU", 100)),
                    CancellationToken.None);
            importJob.IsSuccess.Should().BeTrue();
            importJobId = importJob.Value!.Id;

            var started = await new StartImportJobCommandHandler(importJobs, db, outbox, tenant)
                .Handle(new StartImportJobCommand(importJobId), CancellationToken.None);
            started.IsSuccess.Should().BeTrue();
            started.Value!.Status.Should().Be(ImportJob.Running);

            var progress = await new UpdateImportJobProgressCommandHandler(importJobs, db)
                .Handle(new UpdateImportJobProgressCommand(importJobId,
                    new UpdateImportJobProgressRequest(95, 5, null)),
                    CancellationToken.None);
            progress.IsSuccess.Should().BeTrue();
            progress.Value!.ProcessedRows.Should().Be(95);
            progress.Value.FailedRows.Should().Be(5);

            var completed = await new CompleteImportJobCommandHandler(importJobs, db, outbox, tenant)
                .Handle(new CompleteImportJobCommand(importJobId), CancellationToken.None);
            completed.IsSuccess.Should().BeTrue();
            completed.Value!.Status.Should().Be(ImportJob.Completed);

            var exportJob = await new CreateExportJobCommandHandler(exportJobs, db)
                .Handle(new CreateExportJobCommand(new CreateExportJobRequest("SKU")),
                    CancellationToken.None);
            exportJob.IsSuccess.Should().BeTrue();
            exportJobId = exportJob.Value!.Id;

            var exportStarted = await new StartExportJobCommandHandler(exportJobs, db, outbox, tenant)
                .Handle(new StartExportJobCommand(exportJobId), CancellationToken.None);
            exportStarted.IsSuccess.Should().BeTrue();

            var exportCompleted = await new CompleteExportJobCommandHandler(
                    exportJobs, db, outbox, tenant)
                .Handle(new CompleteExportJobCommand(exportJobId,
                    new CompleteExportJobRequest("/exports/sku-2026-12-04.csv")),
                    CancellationToken.None);
            exportCompleted.IsSuccess.Should().BeTrue();
            exportCompleted.Value!.Status.Should().Be(ExportJob.Completed);
            exportCompleted.Value.FileLocation.Should().Be("/exports/sku-2026-12-04.csv");
        }

        // A fresh context re-reads the whole flow from the database.
        using (var db = _fixture.CreateDbContext())
        {
            var system = await db.ExternalSystems.FirstOrDefaultAsync(s => s.Id == systemId);
            system!.Status.Should().Be(ExternalSystem.Active);

            var config = await db.IntegrationConfigs.FirstOrDefaultAsync(c => c.Id == configId);
            config!.ConfigKey.Should().Be("api.key");
            config.IsSecret.Should().BeTrue();

            var webhook = await db.Webhooks.FirstOrDefaultAsync(w => w.Id == webhookId);
            webhook!.EventType.Should().Be("PosSaleCompleted");

            var delivery = await db.WebhookDeliveries.FirstOrDefaultAsync(d => d.Id == deliveryId);
            delivery!.Status.Should().Be(WebhookDelivery.Delivered);
            delivery.Attempts.Should().Be(1);

            var importJob = await db.ImportJobs.FirstOrDefaultAsync(j => j.Id == importJobId);
            importJob!.Status.Should().Be(ImportJob.Completed);
            importJob.ProcessedRows.Should().Be(95);
            importJob.FailedRows.Should().Be(5);

            var exportJob = await db.ExportJobs.FirstOrDefaultAsync(j => j.Id == exportJobId);
            exportJob!.Status.Should().Be(ExportJob.Completed);
            exportJob.FileLocation.Should().Be("/exports/sku-2026-12-04.csv");

            var outbox = await db.OutboxEvents
                .Where(e => e.TenantId == _fixture.TenantId)
                .Select(e => e.EventType)
                .ToListAsync();
            outbox.Should().Contain("ExternalSystemRegistered");
            outbox.Should().Contain("WebhookRegistered");
            outbox.Should().Contain("WebhookDeliveryRecorded");
            outbox.Should().Contain("WebhookDeliveryDelivered");
            outbox.Should().Contain("ImportJobStarted");
            outbox.Should().Contain("ImportJobCompleted");
            outbox.Should().Contain("ExportJobStarted");
            outbox.Should().Contain("ExportJobCompleted");
            outbox.Should().NotContain("WebhookDeliveryFailed");
            outbox.Should().NotContain("ImportJobFailed");
            outbox.Should().NotContain("ExportJobFailed");
        }
    }

    [RequiresPostgres]
    public async Task UniqueConstraints_EnforcedByDatabase_SystemCode_AndConfigKey()
    {
        var code = "PAY-" + Guid.NewGuid().ToString("N")[..8];

        using (var db = _fixture.CreateDbContext())
        {
            var system = ExternalSystem.Create(code, "Payment Gateway", "PAYMENT", null).Value!;
            db.ExternalSystems.Add(system);
            await db.SaveChangesAsync();

            var duplicate = ExternalSystem.Create(code, "Another Gateway", "PAYMENT", null).Value!;
            db.ExternalSystems.Add(duplicate);
            var act = async () => await db.SaveChangesAsync();
            await act.Should().ThrowAsync<DbUpdateException>();
            db.Entry(duplicate).State = EntityState.Detached;

            var config = IntegrationConfig.Create(system.Id, "api.key", "v", false).Value!;
            db.IntegrationConfigs.Add(config);
            await db.SaveChangesAsync();

            var duplicateConfig = IntegrationConfig.Create(system.Id, "api.key", "other", false).Value!;
            db.IntegrationConfigs.Add(duplicateConfig);
            var act2 = async () => await db.SaveChangesAsync();
            await act2.Should().ThrowAsync<DbUpdateException>();
        }
    }

    [RequiresPostgres]
    public async Task TenantFilter_HidesOtherTenantsRows()
    {
        var otherTenantId = Guid.NewGuid();
        Guid otherSystemId;

        using (var otherDb = _fixture.CreateDbContext(otherTenantId))
        {
            var tenant = new FixedTenantProvider(otherTenantId);
            var handler = new CreateExternalSystemCommandHandler(
                new ExternalSystemRepository(otherDb), otherDb,
                new OutboxWriter(otherDb, tenant), tenant);

            var result = await handler.Handle(
                new CreateExternalSystemCommand(new CreateExternalSystemRequest(
                    "PAY-GW", "Payment Gateway", "PAYMENT", null)),
                CancellationToken.None);
            result.IsSuccess.Should().BeTrue();
            otherSystemId = result.Value!.Id;
        }

        try
        {
            using (var db = _fixture.CreateDbContext())
            {
                var system = await db.ExternalSystems.FirstOrDefaultAsync(s => s.Id == otherSystemId);
                system.Should().BeNull();

                var list = await db.ExternalSystems.ToListAsync();
                list.Should().NotContain(s => s.Id == otherSystemId);
            }
        }
        finally
        {
            // The fixture only cleans the fixture tenant — remove the
            // other tenant's row directly.
            using (var otherDb = _fixture.CreateDbContext(otherTenantId))
            {
                var system = await otherDb.ExternalSystems.IgnoreQueryFilters()
                    .FirstOrDefaultAsync(s => s.Id == otherSystemId);
                if (system is not null)
                {
                    otherDb.ExternalSystems.Remove(system);
                    await otherDb.SaveChangesAsync();
                }
            }
        }
    }

    [RequiresPostgres]
    public async Task ForeignKeys_Enforced_Restrict_ConfigWebhookAndDelivery()
    {
        Guid systemId;
        Guid webhookId;

        using (var db = _fixture.CreateDbContext())
        {
            var system = ExternalSystem.Create(
                "PAY-" + Guid.NewGuid().ToString("N")[..8],
                "Payment Gateway", "PAYMENT", null).Value!;
            db.ExternalSystems.Add(system);
            await db.SaveChangesAsync();
            systemId = system.Id;

            var config = IntegrationConfig.Create(systemId, "api.key", "v", false).Value!;
            db.IntegrationConfigs.Add(config);
            await db.SaveChangesAsync();

            db.ExternalSystems.Remove(system);
            var act = async () => await db.SaveChangesAsync();
            await act.Should().ThrowAsync<DbUpdateException>();
            db.Entry(system).State = EntityState.Unchanged;

            var webhook = Webhook.Create(systemId, "PosSaleCompleted", "https://x.example.com/hook").Value!;
            db.Webhooks.Add(webhook);
            await db.SaveChangesAsync();
            webhookId = webhook.Id;

            db.ExternalSystems.Remove(system);
            var act2 = async () => await db.SaveChangesAsync();
            await act2.Should().ThrowAsync<DbUpdateException>();
            db.Entry(system).State = EntityState.Unchanged;

            var delivery = WebhookDelivery.Create(webhookId, "{}").Value!;
            db.WebhookDeliveries.Add(delivery);
            await db.SaveChangesAsync();

            db.Webhooks.Remove(webhook);
            var act3 = async () => await db.SaveChangesAsync();
            await act3.Should().ThrowAsync<DbUpdateException>();
        }

        // Both parents still exist — the deletes were refused.
        using (var db = _fixture.CreateDbContext())
        {
            var system = await db.ExternalSystems.FirstOrDefaultAsync(s => s.Id == systemId);
            system.Should().NotBeNull();

            var webhook = await db.Webhooks.FirstOrDefaultAsync(w => w.Id == webhookId);
            webhook.Should().NotBeNull();
        }
    }

    [RequiresPostgres]
    public async Task EfInboxStore_RecordsExactlyOnce()
    {
        var eventId = "IntegrationTest:" + Guid.NewGuid().ToString("N");

        using (var db = _fixture.CreateDbContext())
        {
            var inbox = new EfInboxStore(db);

            var first = await inbox.TryRecordAsync(eventId, _fixture.TenantId);
            first.Should().BeTrue();
            await db.SaveChangesAsync();

            var second = await inbox.TryRecordAsync(eventId, _fixture.TenantId);
            second.Should().BeFalse();
            await db.SaveChangesAsync();
        }
    }
}
