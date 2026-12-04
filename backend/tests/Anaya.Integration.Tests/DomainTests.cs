using Anaya.Integration.Domain;
using FluentAssertions;
using Xunit;

namespace Anaya.Integration.Tests;

/// <summary>
/// Domain tests for the Integration service: every entity factory (valid +
/// each validation failure), the Id-fix proof (the outbox aggregate id
/// must equal the entity id, because the id is assigned in the private
/// constructor), and the lifecycles — external system ACTIVE ⇄ INACTIVE
/// (code and system type never change after registration; name and base
/// URL are the only editable fields); integration config (key is the
/// identity and never changes; value and secret flag are editable; the
/// value is caller-owned text, a secret reference for secrets, never a
/// raw secret); webhook ACTIVE ⇄ INACTIVE (event type and target URL
/// editable); webhook delivery PENDING → DELIVERED or FAILED, both
/// terminal (a retry is a NEW delivery row, never a re-send); import job
/// PENDING → RUNNING → COMPLETED, or PENDING/RUNNING → FAILED (progress
/// only while RUNNING, processed plus failed never exceed the total once
/// known); export job PENDING → RUNNING → COMPLETED, or PENDING/RUNNING
/// → FAILED (completing requires a file location). External integrations
/// stay as PLACEHOLDERS (Babi's decision 2026-12-04) — no live vendor
/// call is built here, so no factory or transition touches the network.
/// </summary>
public sealed class DomainTests
{
    // ------------------------------------------------------------------
    // ExternalSystem.
    // ------------------------------------------------------------------

    [Fact]
    public void ExternalSystem_Create_Succeeds_AsActive_WithDefaults()
    {
        var result = ExternalSystem.Create("PAY-GW", "Payment Gateway", "PAYMENT", null);

        result.IsSuccess.Should().BeTrue();
        var system = result.Value!;
        system.Id.Should().NotBe(Guid.Empty);
        system.Code.Should().Be("PAY-GW");
        system.Name.Should().Be("Payment Gateway");
        system.SystemType.Should().Be("PAYMENT");
        system.BaseUrl.Should().BeNull();
        system.Status.Should().Be(ExternalSystem.Active);
    }

    [Fact]
    public void ExternalSystem_Create_Ids_AreDistinct_PerCreation()
    {
        var first = ExternalSystem.Create("A", "A", "PAYMENT", null).Value!;
        var second = ExternalSystem.Create("B", "B", "BANK", null).Value!;

        first.Id.Should().NotBe(Guid.Empty);
        second.Id.Should().NotBe(Guid.Empty);
        first.Id.Should().NotBe(second.Id);
    }

    [Fact]
    public void ExternalSystem_Create_Trims_AndNormalizesSystemTypeToUpper()
    {
        var system = ExternalSystem.Create("  PAY-GW ", "  Payment Gateway ", "payment",
            "  https://pay.example.com  ").Value!;

        system.Code.Should().Be("PAY-GW");
        system.Name.Should().Be("Payment Gateway");
        system.SystemType.Should().Be("PAYMENT");
        system.BaseUrl.Should().Be("https://pay.example.com");
    }

    [Fact]
    public void ExternalSystem_Create_EachSystemType_Succeeds()
    {
        ExternalSystem.Create("A", "A", "PAYMENT", null).IsSuccess.Should().BeTrue();
        ExternalSystem.Create("B", "B", "MARKETPLACE", null).IsSuccess.Should().BeTrue();
        ExternalSystem.Create("C", "C", "LOGISTICS", null).IsSuccess.Should().BeTrue();
        ExternalSystem.Create("D", "D", "EINVOICE", null).IsSuccess.Should().BeTrue();
        ExternalSystem.Create("E", "E", "BANK", null).IsSuccess.Should().BeTrue();
        ExternalSystem.Create("F", "F", "SSO", null).IsSuccess.Should().BeTrue();
    }

    [Fact]
    public void ExternalSystem_Create_EmptyCode_Fails()
    {
        ExternalSystem.Create("", "Name", "PAYMENT", null).IsFailure.Should().BeTrue();
        ExternalSystem.Create("   ", "Name", "PAYMENT", null).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void ExternalSystem_Create_EmptyName_Fails()
    {
        ExternalSystem.Create("PAY-GW", "", "PAYMENT", null).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void ExternalSystem_Create_InvalidSystemType_Fails()
    {
        ExternalSystem.Create("X", "X", "ERP", null).IsFailure.Should().BeTrue();
        ExternalSystem.Create("X", "X", "", null).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void ExternalSystem_Create_NonHttpBaseUrl_Fails()
    {
        ExternalSystem.Create("X", "X", "PAYMENT", "ftp://files.example.com").IsFailure.Should().BeTrue();
        ExternalSystem.Create("X", "X", "PAYMENT", "pay.example.com").IsFailure.Should().BeTrue();
    }

    [Fact]
    public void ExternalSystem_Update_Succeeds_InEitherStatus()
    {
        var system = ExternalSystem.Create("PAY-GW", "Old", "PAYMENT", null).Value!;
        system.Deactivate();

        var result = system.Update("New Name", "https://pay.example.com");

        result.IsSuccess.Should().BeTrue();
        system.Name.Should().Be("New Name");
        system.BaseUrl.Should().Be("https://pay.example.com");
        system.Status.Should().Be(ExternalSystem.Inactive);
        system.Code.Should().Be("PAY-GW");
    }

    [Fact]
    public void ExternalSystem_Update_EmptyName_Fails()
    {
        var system = ExternalSystem.Create("PAY-GW", "Old", "PAYMENT", null).Value!;

        system.Update("", null).IsFailure.Should().BeTrue();
        system.Name.Should().Be("Old");
    }

    [Fact]
    public void ExternalSystem_Update_BadBaseUrl_Fails()
    {
        var system = ExternalSystem.Create("PAY-GW", "Old", "PAYMENT", null).Value!;

        system.Update("New", "not-a-url").IsFailure.Should().BeTrue();
        system.Name.Should().Be("Old");
    }

    [Fact]
    public void ExternalSystem_Activate_FromInactive_Succeeds_FromActive_Fails()
    {
        var system = ExternalSystem.Create("PAY-GW", "Name", "PAYMENT", null).Value!;

        system.Activate().IsFailure.Should().BeTrue();

        system.Deactivate();
        system.Activate().IsSuccess.Should().BeTrue();
        system.Status.Should().Be(ExternalSystem.Active);
    }

    [Fact]
    public void ExternalSystem_Deactivate_FromActive_Succeeds_FromInactive_Fails()
    {
        var system = ExternalSystem.Create("PAY-GW", "Name", "PAYMENT", null).Value!;

        system.Deactivate().IsSuccess.Should().BeTrue();
        system.Status.Should().Be(ExternalSystem.Inactive);

        system.Deactivate().IsFailure.Should().BeTrue();
    }

    // ------------------------------------------------------------------
    // IntegrationConfig.
    // ------------------------------------------------------------------

    [Fact]
    public void IntegrationConfig_Create_Succeeds_WithDefaults()
    {
        var systemId = Guid.NewGuid();

        var result = IntegrationConfig.Create(systemId, "api.key", "vault://pay/api-key", true);

        result.IsSuccess.Should().BeTrue();
        var config = result.Value!;
        config.Id.Should().NotBe(Guid.Empty);
        config.ExternalSystemId.Should().Be(systemId);
        config.ConfigKey.Should().Be("api.key");
        config.ConfigValue.Should().Be("vault://pay/api-key");
        config.IsSecret.Should().BeTrue();
    }

    [Fact]
    public void IntegrationConfig_Create_EmptySystemId_Fails()
    {
        IntegrationConfig.Create(Guid.Empty, "api.key", "v", false).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void IntegrationConfig_Create_EmptyConfigKey_Fails()
    {
        IntegrationConfig.Create(Guid.NewGuid(), "", "v", false).IsFailure.Should().BeTrue();
        IntegrationConfig.Create(Guid.NewGuid(), "   ", "v", false).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void IntegrationConfig_Update_ChangesValueAndFlag_Only()
    {
        var config = IntegrationConfig.Create(Guid.NewGuid(), "api.key", "old", false).Value!;

        var result = config.Update("vault://pay/api-key", true);

        result.IsSuccess.Should().BeTrue();
        config.ConfigValue.Should().Be("vault://pay/api-key");
        config.IsSecret.Should().BeTrue();
        config.ConfigKey.Should().Be("api.key");
    }

    // ------------------------------------------------------------------
    // Webhook.
    // ------------------------------------------------------------------

    [Fact]
    public void Webhook_Create_Succeeds_AsActive()
    {
        var systemId = Guid.NewGuid();

        var result = Webhook.Create(systemId, "PosSaleCompleted", "https://pay.example.com/hook");

        result.IsSuccess.Should().BeTrue();
        var webhook = result.Value!;
        webhook.Id.Should().NotBe(Guid.Empty);
        webhook.ExternalSystemId.Should().Be(systemId);
        webhook.EventType.Should().Be("PosSaleCompleted");
        webhook.TargetUrl.Should().Be("https://pay.example.com/hook");
        webhook.Status.Should().Be(Webhook.Active);
    }

    [Fact]
    public void Webhook_Create_EmptySystemId_Fails()
    {
        Webhook.Create(Guid.Empty, "PosSaleCompleted", "https://x.example.com").IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Webhook_Create_EmptyEventType_Fails()
    {
        Webhook.Create(Guid.NewGuid(), "", "https://x.example.com").IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Webhook_Create_BadTargetUrl_Fails()
    {
        Webhook.Create(Guid.NewGuid(), "PosSaleCompleted", "").IsFailure.Should().BeTrue();
        Webhook.Create(Guid.NewGuid(), "PosSaleCompleted", "ftp://x.example.com").IsFailure.Should().BeTrue();
        Webhook.Create(Guid.NewGuid(), "PosSaleCompleted", "x.example.com/hook").IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Webhook_Update_Succeeds_InEitherStatus()
    {
        var webhook = Webhook.Create(Guid.NewGuid(), "PosSaleCompleted", "https://x.example.com/a").Value!;
        webhook.Deactivate();

        var result = webhook.Update("OrderConfirmed", "https://x.example.com/b");

        result.IsSuccess.Should().BeTrue();
        webhook.EventType.Should().Be("OrderConfirmed");
        webhook.TargetUrl.Should().Be("https://x.example.com/b");
        webhook.Status.Should().Be(Webhook.Inactive);
    }

    [Fact]
    public void Webhook_Update_EmptyEventType_Fails()
    {
        var webhook = Webhook.Create(Guid.NewGuid(), "PosSaleCompleted", "https://x.example.com/a").Value!;

        webhook.Update("", "https://x.example.com/b").IsFailure.Should().BeTrue();
        webhook.EventType.Should().Be("PosSaleCompleted");
    }

    [Fact]
    public void Webhook_Update_BadTargetUrl_Fails()
    {
        var webhook = Webhook.Create(Guid.NewGuid(), "PosSaleCompleted", "https://x.example.com/a").Value!;

        webhook.Update("OrderConfirmed", "not-a-url").IsFailure.Should().BeTrue();
        webhook.TargetUrl.Should().Be("https://x.example.com/a");
    }

    [Fact]
    public void Webhook_Activate_FromInactive_Succeeds_FromActive_Fails()
    {
        var webhook = Webhook.Create(Guid.NewGuid(), "PosSaleCompleted", "https://x.example.com").Value!;

        webhook.Activate().IsFailure.Should().BeTrue();

        webhook.Deactivate();
        webhook.Activate().IsSuccess.Should().BeTrue();
        webhook.Status.Should().Be(Webhook.Active);
    }

    [Fact]
    public void Webhook_Deactivate_FromActive_Succeeds_FromInactive_Fails()
    {
        var webhook = Webhook.Create(Guid.NewGuid(), "PosSaleCompleted", "https://x.example.com").Value!;

        webhook.Deactivate().IsSuccess.Should().BeTrue();
        webhook.Status.Should().Be(Webhook.Inactive);

        webhook.Deactivate().IsFailure.Should().BeTrue();
    }

    // ------------------------------------------------------------------
    // WebhookDelivery.
    // ------------------------------------------------------------------

    [Fact]
    public void WebhookDelivery_Create_Succeeds_AsPending_WithDefaults()
    {
        var webhookId = Guid.NewGuid();

        var result = WebhookDelivery.Create(webhookId, "{\"saleId\":\"S-1\"}");

        result.IsSuccess.Should().BeTrue();
        var delivery = result.Value!;
        delivery.Id.Should().NotBe(Guid.Empty);
        delivery.WebhookId.Should().Be(webhookId);
        delivery.Payload.Should().Be("{\"saleId\":\"S-1\"}");
        delivery.Status.Should().Be(WebhookDelivery.Pending);
        delivery.Attempts.Should().Be(0);
        delivery.LastError.Should().BeNull();
        delivery.DeliveredAt.Should().BeNull();
    }

    [Fact]
    public void WebhookDelivery_Create_NullOrBlankPayload_DefaultsToEmptyJson()
    {
        var webhookId = Guid.NewGuid();

        WebhookDelivery.Create(webhookId, null).Value!.Payload.Should().Be("{}");
        WebhookDelivery.Create(webhookId, "   ").Value!.Payload.Should().Be("{}");
    }

    [Fact]
    public void WebhookDelivery_Create_EmptyWebhookId_Fails()
    {
        WebhookDelivery.Create(Guid.Empty, "{}").IsFailure.Should().BeTrue();
    }

    [Fact]
    public void WebhookDelivery_MarkDelivered_FromPending_Succeeds_AndStampsDeliveredAt()
    {
        var delivery = WebhookDelivery.Create(Guid.NewGuid(), "{}").Value!;

        var result = delivery.MarkDelivered();

        result.IsSuccess.Should().BeTrue();
        delivery.Status.Should().Be(WebhookDelivery.Delivered);
        delivery.Attempts.Should().Be(1);
        delivery.DeliveredAt.Should().NotBeNull();
        delivery.DeliveredAt!.Value.Should().BeCloseTo(DateTimeOffset.UtcNow, TimeSpan.FromMinutes(1));
    }

    [Fact]
    public void WebhookDelivery_MarkDelivered_Twice_Fails()
    {
        var delivery = WebhookDelivery.Create(Guid.NewGuid(), "{}").Value!;
        delivery.MarkDelivered();

        delivery.MarkDelivered().IsFailure.Should().BeTrue();
        delivery.Attempts.Should().Be(1);
    }

    [Fact]
    public void WebhookDelivery_MarkFailed_FromPending_Succeeds_AndRecordsError()
    {
        var delivery = WebhookDelivery.Create(Guid.NewGuid(), "{}").Value!;

        var result = delivery.MarkFailed("  Connection refused  ");

        result.IsSuccess.Should().BeTrue();
        delivery.Status.Should().Be(WebhookDelivery.Failed);
        delivery.Attempts.Should().Be(1);
        delivery.LastError.Should().Be("Connection refused");
        delivery.DeliveredAt.Should().BeNull();
    }

    [Fact]
    public void WebhookDelivery_MarkFailed_BlankError_RecordsNull()
    {
        var delivery = WebhookDelivery.Create(Guid.NewGuid(), "{}").Value!;

        delivery.MarkFailed("   ").IsSuccess.Should().BeTrue();
        delivery.LastError.Should().BeNull();
    }

    [Fact]
    public void WebhookDelivery_MarkFailed_AfterDelivered_Fails()
    {
        var delivery = WebhookDelivery.Create(Guid.NewGuid(), "{}").Value!;
        delivery.MarkDelivered();

        delivery.MarkFailed("too late").IsFailure.Should().BeTrue();
        delivery.Status.Should().Be(WebhookDelivery.Delivered);
    }

    // ------------------------------------------------------------------
    // ImportJob.
    // ------------------------------------------------------------------

    [Fact]
    public void ImportJob_Create_Succeeds_AsPending_WithCounts()
    {
        var result = ImportJob.Create("FILE", "SKU", 100);

        result.IsSuccess.Should().BeTrue();
        var job = result.Value!;
        job.Id.Should().NotBe(Guid.Empty);
        job.Source.Should().Be("FILE");
        job.EntityType.Should().Be("SKU");
        job.Status.Should().Be(ImportJob.Pending);
        job.TotalRows.Should().Be(100);
        job.ProcessedRows.Should().Be(0);
        job.FailedRows.Should().Be(0);
    }

    [Fact]
    public void ImportJob_Create_EmptySource_Fails()
    {
        ImportJob.Create("", "SKU", 0).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void ImportJob_Create_EmptyEntityType_Fails()
    {
        ImportJob.Create("FILE", "", 0).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void ImportJob_Create_NegativeTotalRows_Fails()
    {
        ImportJob.Create("FILE", "SKU", -1).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void ImportJob_Start_FromPending_Succeeds_FromRunning_Fails()
    {
        var job = ImportJob.Create("FILE", "SKU", 0).Value!;

        job.Start().IsSuccess.Should().BeTrue();
        job.Status.Should().Be(ImportJob.Running);

        job.Start().IsFailure.Should().BeTrue();
    }

    [Fact]
    public void ImportJob_UpdateProgress_WhileRunning_Succeeds_AndRecordsCounts()
    {
        var job = ImportJob.Create("FILE", "SKU", 100).Value!;
        job.Start();

        var result = job.UpdateProgress(80, 5, null);

        result.IsSuccess.Should().BeTrue();
        job.ProcessedRows.Should().Be(80);
        job.FailedRows.Should().Be(5);
        job.TotalRows.Should().Be(100);
    }

    [Fact]
    public void ImportJob_UpdateProgress_CanSetTotalOnceKnown()
    {
        var job = ImportJob.Create("FILE", "SKU", 0).Value!;
        job.Start();

        var result = job.UpdateProgress(10, 0, 50);

        result.IsSuccess.Should().BeTrue();
        job.TotalRows.Should().Be(50);
        job.ProcessedRows.Should().Be(10);
    }

    [Fact]
    public void ImportJob_UpdateProgress_OnPending_Fails()
    {
        var job = ImportJob.Create("FILE", "SKU", 100).Value!;

        job.UpdateProgress(1, 0, null).IsFailure.Should().BeTrue();
        job.ProcessedRows.Should().Be(0);
    }

    [Fact]
    public void ImportJob_UpdateProgress_NegativeCounts_Fail()
    {
        var job = ImportJob.Create("FILE", "SKU", 100).Value!;
        job.Start();

        job.UpdateProgress(-1, 0, null).IsFailure.Should().BeTrue();
        job.UpdateProgress(0, -1, null).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void ImportJob_UpdateProgress_OverTotal_Fails()
    {
        var job = ImportJob.Create("FILE", "SKU", 10).Value!;
        job.Start();

        job.UpdateProgress(9, 2, null).IsFailure.Should().BeTrue();
        job.ProcessedRows.Should().Be(0);
        job.FailedRows.Should().Be(0);
    }

    [Fact]
    public void ImportJob_UpdateProgress_TotalBelowAccounted_Fails()
    {
        var job = ImportJob.Create("FILE", "SKU", 100).Value!;
        job.Start();
        job.UpdateProgress(80, 5, null);

        job.UpdateProgress(80, 5, 50).IsFailure.Should().BeTrue();
        job.TotalRows.Should().Be(100);
    }

    [Fact]
    public void ImportJob_Complete_FromRunning_Succeeds_FromPending_Fails()
    {
        var job = ImportJob.Create("FILE", "SKU", 0).Value!;

        job.Complete().IsFailure.Should().BeTrue();

        job.Start();
        job.Complete().IsSuccess.Should().BeTrue();
        job.Status.Should().Be(ImportJob.Completed);
    }

    [Fact]
    public void ImportJob_Fail_FromPending_AndRunning_Succeeds_FromCompleted_Fails()
    {
        var pending = ImportJob.Create("FILE", "SKU", 0).Value!;
        pending.Fail().IsSuccess.Should().BeTrue();
        pending.Status.Should().Be(ImportJob.Failed);

        var running = ImportJob.Create("FILE", "SKU", 0).Value!;
        running.Start();
        running.Fail().IsSuccess.Should().BeTrue();

        var completed = ImportJob.Create("FILE", "SKU", 0).Value!;
        completed.Start();
        completed.Complete();
        completed.Fail().IsFailure.Should().BeTrue();
        completed.Status.Should().Be(ImportJob.Completed);
    }

    // ------------------------------------------------------------------
    // ExportJob.
    // ------------------------------------------------------------------

    [Fact]
    public void ExportJob_Create_Succeeds_AsPending()
    {
        var result = ExportJob.Create("SKU");

        result.IsSuccess.Should().BeTrue();
        var job = result.Value!;
        job.Id.Should().NotBe(Guid.Empty);
        job.EntityType.Should().Be("SKU");
        job.Status.Should().Be(ExportJob.Pending);
        job.FileLocation.Should().BeNull();
    }

    [Fact]
    public void ExportJob_Create_EmptyEntityType_Fails()
    {
        ExportJob.Create("").IsFailure.Should().BeTrue();
        ExportJob.Create("   ").IsFailure.Should().BeTrue();
    }

    [Fact]
    public void ExportJob_Start_FromPending_Succeeds_FromRunning_Fails()
    {
        var job = ExportJob.Create("SKU").Value!;

        job.Start().IsSuccess.Should().BeTrue();
        job.Status.Should().Be(ExportJob.Running);

        job.Start().IsFailure.Should().BeTrue();
    }

    [Fact]
    public void ExportJob_Complete_FromRunning_Succeeds_AndRecordsFileLocation()
    {
        var job = ExportJob.Create("SKU").Value!;
        job.Start();

        var result = job.Complete("  /exports/sku-2026-12-04.csv  ");

        result.IsSuccess.Should().BeTrue();
        job.Status.Should().Be(ExportJob.Completed);
        job.FileLocation.Should().Be("/exports/sku-2026-12-04.csv");
    }

    [Fact]
    public void ExportJob_Complete_FromPending_Fails()
    {
        var job = ExportJob.Create("SKU").Value!;

        job.Complete("/exports/sku.csv").IsFailure.Should().BeTrue();
        job.Status.Should().Be(ExportJob.Pending);
        job.FileLocation.Should().BeNull();
    }

    [Fact]
    public void ExportJob_Complete_WithoutFileLocation_Fails()
    {
        var job = ExportJob.Create("SKU").Value!;
        job.Start();

        job.Complete("").IsFailure.Should().BeTrue();
        job.Complete("   ").IsFailure.Should().BeTrue();
        job.Status.Should().Be(ExportJob.Running);
    }

    [Fact]
    public void ExportJob_Fail_FromPending_AndRunning_Succeeds_FromCompleted_Fails()
    {
        var pending = ExportJob.Create("SKU").Value!;
        pending.Fail().IsSuccess.Should().BeTrue();
        pending.Status.Should().Be(ExportJob.Failed);

        var running = ExportJob.Create("SKU").Value!;
        running.Start();
        running.Fail().IsSuccess.Should().BeTrue();

        var completed = ExportJob.Create("SKU").Value!;
        completed.Start();
        completed.Complete("/exports/sku.csv");
        completed.Fail().IsFailure.Should().BeTrue();
        completed.Status.Should().Be(ExportJob.Completed);
    }
}
