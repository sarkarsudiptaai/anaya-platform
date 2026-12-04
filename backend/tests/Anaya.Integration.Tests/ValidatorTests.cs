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
using Anaya.Shared.Kernel;
using FluentAssertions;
using FluentValidation;
using Xunit;

namespace Anaya.Integration.Tests;

/// <summary>
/// One valid + one invalid case per validator (25 commands + 12 queries =
/// 37 validators; 45 facts — a few validators get a second invalid case,
/// e.g. a bad URL as well as a bad type). Validators mirror the domain
/// invariants and the DDL CHECK values;
/// uniqueness and state are checked in handlers, never here. Nested rules
/// report PropertyName as Request.&lt;field&gt; — the "Request." prefix is
/// asserted wherever a *Request record is involved, because the Api's 400
/// responses surface these names to clients. Paging rules report
/// "Paging.Page" / "Paging.PageSize".
/// </summary>
public sealed class ValidatorTests
{
    private static void Valid<T>(IValidator<T> validator, T instance) =>
        validator.Validate(instance).IsValid.Should().BeTrue();

    private static void Invalid<T>(IValidator<T> validator, T instance, string propertyName) =>
        validator.Validate(instance).Errors.Should()
            .Contain(e => e.PropertyName == propertyName);

    private static CreateExternalSystemRequest ValidSystemRequest() =>
        new("PAY-GW", "Payment Gateway", "PAYMENT", "https://pay.example.com");

    private static UpdateExternalSystemRequest ValidUpdateSystemRequest() =>
        new("Renamed Gateway", null);

    private static CreateIntegrationConfigRequest ValidConfigRequest() =>
        new(Guid.NewGuid(), "api.key", "vault://pay/api-key", true);

    private static UpdateIntegrationConfigRequest ValidUpdateConfigRequest() =>
        new("vault://pay/api-key-v2", false);

    private static CreateWebhookRequest ValidWebhookRequest() =>
        new(Guid.NewGuid(), "PosSaleCompleted", "https://pay.example.com/hook");

    private static UpdateWebhookRequest ValidUpdateWebhookRequest() =>
        new("OrderConfirmed", "https://pay.example.com/hook2");

    private static RecordWebhookDeliveryRequest ValidRecordDeliveryRequest() =>
        new(Guid.NewGuid(), "{\"saleId\":\"S-1\"}");

    private static MarkWebhookDeliveryFailedRequest ValidMarkFailedRequest() =>
        new("Connection refused");

    private static CreateImportJobRequest ValidCreateImportRequest() =>
        new("FILE", "SKU", 100);

    private static UpdateImportJobProgressRequest ValidUpdateProgressRequest() =>
        new(80, 5, null);

    private static CreateExportJobRequest ValidCreateExportRequest() =>
        new("SKU");

    private static CompleteExportJobRequest ValidCompleteExportRequest() =>
        new("/exports/sku-2026-12-04.csv");

    // ------------------------------------------------------------------
    // External system commands.
    // ------------------------------------------------------------------

    [Fact]
    public void CreateExternalSystemValidator_Valid_Passes_InvalidSystemType_Fails()
    {
        var validator = new CreateExternalSystemCommandValidator();
        Valid(validator, new CreateExternalSystemCommand(ValidSystemRequest()));
        Invalid(validator,
            new CreateExternalSystemCommand(ValidSystemRequest() with { SystemType = "ERP" }),
            "Request.SystemType");
    }

    [Fact]
    public void CreateExternalSystemValidator_Valid_Passes_EmptyCode_Fails()
    {
        var validator = new CreateExternalSystemCommandValidator();
        Valid(validator, new CreateExternalSystemCommand(ValidSystemRequest()));
        Invalid(validator,
            new CreateExternalSystemCommand(ValidSystemRequest() with { Code = "" }),
            "Request.Code");
    }

    [Fact]
    public void CreateExternalSystemValidator_Valid_Passes_BadBaseUrl_Fails()
    {
        var validator = new CreateExternalSystemCommandValidator();
        Valid(validator, new CreateExternalSystemCommand(ValidSystemRequest()));
        Invalid(validator,
            new CreateExternalSystemCommand(ValidSystemRequest() with { BaseUrl = "ftp://pay.example.com" }),
            "Request.BaseUrl");
    }

    [Fact]
    public void UpdateExternalSystemValidator_Valid_Passes_EmptyName_Fails()
    {
        var validator = new UpdateExternalSystemCommandValidator();
        Valid(validator, new UpdateExternalSystemCommand(Guid.NewGuid(), ValidUpdateSystemRequest()));
        Invalid(validator,
            new UpdateExternalSystemCommand(Guid.NewGuid(), ValidUpdateSystemRequest() with { Name = "" }),
            "Request.Name");
    }

    [Fact]
    public void UpdateExternalSystemValidator_Valid_Passes_EmptyId_Fails()
    {
        var validator = new UpdateExternalSystemCommandValidator();
        Valid(validator, new UpdateExternalSystemCommand(Guid.NewGuid(), ValidUpdateSystemRequest()));
        Invalid(validator,
            new UpdateExternalSystemCommand(Guid.Empty, ValidUpdateSystemRequest()),
            "ExternalSystemId");
    }

    [Fact]
    public void ActivateExternalSystemValidator_Valid_Passes_EmptyId_Fails()
    {
        var validator = new ActivateExternalSystemCommandValidator();
        Valid(validator, new ActivateExternalSystemCommand(Guid.NewGuid()));
        Invalid(validator, new ActivateExternalSystemCommand(Guid.Empty), "ExternalSystemId");
    }

    [Fact]
    public void DeactivateExternalSystemValidator_Valid_Passes_EmptyId_Fails()
    {
        var validator = new DeactivateExternalSystemCommandValidator();
        Valid(validator, new DeactivateExternalSystemCommand(Guid.NewGuid()));
        Invalid(validator, new DeactivateExternalSystemCommand(Guid.Empty), "ExternalSystemId");
    }

    [Fact]
    public void DeleteExternalSystemValidator_Valid_Passes_EmptyId_Fails()
    {
        var validator = new DeleteExternalSystemCommandValidator();
        Valid(validator, new DeleteExternalSystemCommand(Guid.NewGuid()));
        Invalid(validator, new DeleteExternalSystemCommand(Guid.Empty), "ExternalSystemId");
    }

    // ------------------------------------------------------------------
    // Integration config commands.
    // ------------------------------------------------------------------

    [Fact]
    public void CreateIntegrationConfigValidator_Valid_Passes_EmptyKey_Fails()
    {
        var validator = new CreateIntegrationConfigCommandValidator();
        Valid(validator, new CreateIntegrationConfigCommand(ValidConfigRequest()));
        Invalid(validator,
            new CreateIntegrationConfigCommand(ValidConfigRequest() with { ConfigKey = "" }),
            "Request.ConfigKey");
    }

    [Fact]
    public void CreateIntegrationConfigValidator_Valid_Passes_EmptySystemId_Fails()
    {
        var validator = new CreateIntegrationConfigCommandValidator();
        Valid(validator, new CreateIntegrationConfigCommand(ValidConfigRequest()));
        Invalid(validator,
            new CreateIntegrationConfigCommand(ValidConfigRequest() with { ExternalSystemId = Guid.Empty }),
            "Request.ExternalSystemId");
    }

    [Fact]
    public void UpdateIntegrationConfigValidator_Valid_Passes_EmptyId_Fails()
    {
        var validator = new UpdateIntegrationConfigCommandValidator();
        Valid(validator, new UpdateIntegrationConfigCommand(Guid.NewGuid(), ValidUpdateConfigRequest()));
        Invalid(validator,
            new UpdateIntegrationConfigCommand(Guid.Empty, ValidUpdateConfigRequest()),
            "IntegrationConfigId");
    }

    [Fact]
    public void DeleteIntegrationConfigValidator_Valid_Passes_EmptyId_Fails()
    {
        var validator = new DeleteIntegrationConfigCommandValidator();
        Valid(validator, new DeleteIntegrationConfigCommand(Guid.NewGuid()));
        Invalid(validator, new DeleteIntegrationConfigCommand(Guid.Empty), "IntegrationConfigId");
    }

    // ------------------------------------------------------------------
    // Webhook commands.
    // ------------------------------------------------------------------

    [Fact]
    public void CreateWebhookValidator_Valid_Passes_BadTargetUrl_Fails()
    {
        var validator = new CreateWebhookCommandValidator();
        Valid(validator, new CreateWebhookCommand(ValidWebhookRequest()));
        Invalid(validator,
            new CreateWebhookCommand(ValidWebhookRequest() with { TargetUrl = "not-a-url" }),
            "Request.TargetUrl");
    }

    [Fact]
    public void CreateWebhookValidator_Valid_Passes_EmptyEventType_Fails()
    {
        var validator = new CreateWebhookCommandValidator();
        Valid(validator, new CreateWebhookCommand(ValidWebhookRequest()));
        Invalid(validator,
            new CreateWebhookCommand(ValidWebhookRequest() with { EventType = "" }),
            "Request.EventType");
    }

    [Fact]
    public void UpdateWebhookValidator_Valid_Passes_BadTargetUrl_Fails()
    {
        var validator = new UpdateWebhookCommandValidator();
        Valid(validator, new UpdateWebhookCommand(Guid.NewGuid(), ValidUpdateWebhookRequest()));
        Invalid(validator,
            new UpdateWebhookCommand(Guid.NewGuid(), ValidUpdateWebhookRequest() with { TargetUrl = "ftp://x.example.com" }),
            "Request.TargetUrl");
    }

    [Fact]
    public void UpdateWebhookValidator_Valid_Passes_EmptyId_Fails()
    {
        var validator = new UpdateWebhookCommandValidator();
        Valid(validator, new UpdateWebhookCommand(Guid.NewGuid(), ValidUpdateWebhookRequest()));
        Invalid(validator,
            new UpdateWebhookCommand(Guid.Empty, ValidUpdateWebhookRequest()),
            "WebhookId");
    }

    [Fact]
    public void ActivateWebhookValidator_Valid_Passes_EmptyId_Fails()
    {
        var validator = new ActivateWebhookCommandValidator();
        Valid(validator, new ActivateWebhookCommand(Guid.NewGuid()));
        Invalid(validator, new ActivateWebhookCommand(Guid.Empty), "WebhookId");
    }

    [Fact]
    public void DeactivateWebhookValidator_Valid_Passes_EmptyId_Fails()
    {
        var validator = new DeactivateWebhookCommandValidator();
        Valid(validator, new DeactivateWebhookCommand(Guid.NewGuid()));
        Invalid(validator, new DeactivateWebhookCommand(Guid.Empty), "WebhookId");
    }

    [Fact]
    public void DeleteWebhookValidator_Valid_Passes_EmptyId_Fails()
    {
        var validator = new DeleteWebhookCommandValidator();
        Valid(validator, new DeleteWebhookCommand(Guid.NewGuid()));
        Invalid(validator, new DeleteWebhookCommand(Guid.Empty), "WebhookId");
    }

    // ------------------------------------------------------------------
    // Webhook delivery commands.
    // ------------------------------------------------------------------

    [Fact]
    public void RecordWebhookDeliveryValidator_Valid_Passes_EmptyWebhookId_Fails()
    {
        var validator = new RecordWebhookDeliveryCommandValidator();
        Valid(validator, new RecordWebhookDeliveryCommand(ValidRecordDeliveryRequest()));
        Invalid(validator,
            new RecordWebhookDeliveryCommand(ValidRecordDeliveryRequest() with { WebhookId = Guid.Empty }),
            "Request.WebhookId");
    }

    [Fact]
    public void MarkWebhookDeliveryDeliveredValidator_Valid_Passes_EmptyId_Fails()
    {
        var validator = new MarkWebhookDeliveryDeliveredCommandValidator();
        Valid(validator, new MarkWebhookDeliveryDeliveredCommand(Guid.NewGuid()));
        Invalid(validator, new MarkWebhookDeliveryDeliveredCommand(Guid.Empty), "WebhookDeliveryId");
    }

    [Fact]
    public void MarkWebhookDeliveryFailedValidator_Valid_Passes_EmptyId_Fails()
    {
        var validator = new MarkWebhookDeliveryFailedCommandValidator();
        Valid(validator, new MarkWebhookDeliveryFailedCommand(Guid.NewGuid(), ValidMarkFailedRequest()));
        Invalid(validator,
            new MarkWebhookDeliveryFailedCommand(Guid.Empty, ValidMarkFailedRequest()),
            "WebhookDeliveryId");
    }

    // ------------------------------------------------------------------
    // Import job commands.
    // ------------------------------------------------------------------

    [Fact]
    public void CreateImportJobValidator_Valid_Passes_NegativeTotalRows_Fails()
    {
        var validator = new CreateImportJobCommandValidator();
        Valid(validator, new CreateImportJobCommand(ValidCreateImportRequest()));
        Invalid(validator,
            new CreateImportJobCommand(ValidCreateImportRequest() with { TotalRows = -1 }),
            "Request.TotalRows");
    }

    [Fact]
    public void StartImportJobValidator_Valid_Passes_EmptyId_Fails()
    {
        var validator = new StartImportJobCommandValidator();
        Valid(validator, new StartImportJobCommand(Guid.NewGuid()));
        Invalid(validator, new StartImportJobCommand(Guid.Empty), "ImportJobId");
    }

    [Fact]
    public void UpdateImportJobProgressValidator_Valid_Passes_NegativeProcessedRows_Fails()
    {
        var validator = new UpdateImportJobProgressCommandValidator();
        Valid(validator, new UpdateImportJobProgressCommand(Guid.NewGuid(), ValidUpdateProgressRequest()));
        Invalid(validator,
            new UpdateImportJobProgressCommand(Guid.NewGuid(), ValidUpdateProgressRequest() with { ProcessedRows = -1 }),
            "Request.ProcessedRows");
    }

    [Fact]
    public void UpdateImportJobProgressValidator_Valid_Passes_NegativeTotalRows_Fails()
    {
        var validator = new UpdateImportJobProgressCommandValidator();
        Valid(validator, new UpdateImportJobProgressCommand(Guid.NewGuid(), ValidUpdateProgressRequest()));
        Invalid(validator,
            new UpdateImportJobProgressCommand(Guid.NewGuid(), ValidUpdateProgressRequest() with { TotalRows = -1 }),
            "Request.TotalRows");
    }

    [Fact]
    public void CompleteImportJobValidator_Valid_Passes_EmptyId_Fails()
    {
        var validator = new CompleteImportJobCommandValidator();
        Valid(validator, new CompleteImportJobCommand(Guid.NewGuid()));
        Invalid(validator, new CompleteImportJobCommand(Guid.Empty), "ImportJobId");
    }

    [Fact]
    public void FailImportJobValidator_Valid_Passes_EmptyId_Fails()
    {
        var validator = new FailImportJobCommandValidator();
        Valid(validator, new FailImportJobCommand(Guid.NewGuid()));
        Invalid(validator, new FailImportJobCommand(Guid.Empty), "ImportJobId");
    }

    // ------------------------------------------------------------------
    // Export job commands.
    // ------------------------------------------------------------------

    [Fact]
    public void CreateExportJobValidator_Valid_Passes_EmptyEntityType_Fails()
    {
        var validator = new CreateExportJobCommandValidator();
        Valid(validator, new CreateExportJobCommand(ValidCreateExportRequest()));
        Invalid(validator,
            new CreateExportJobCommand(ValidCreateExportRequest() with { EntityType = "" }),
            "Request.EntityType");
    }

    [Fact]
    public void StartExportJobValidator_Valid_Passes_EmptyId_Fails()
    {
        var validator = new StartExportJobCommandValidator();
        Valid(validator, new StartExportJobCommand(Guid.NewGuid()));
        Invalid(validator, new StartExportJobCommand(Guid.Empty), "ExportJobId");
    }

    [Fact]
    public void CompleteExportJobValidator_Valid_Passes_EmptyFileLocation_Fails()
    {
        var validator = new CompleteExportJobCommandValidator();
        Valid(validator, new CompleteExportJobCommand(Guid.NewGuid(), ValidCompleteExportRequest()));
        Invalid(validator,
            new CompleteExportJobCommand(Guid.NewGuid(), ValidCompleteExportRequest() with { FileLocation = "" }),
            "Request.FileLocation");
    }

    [Fact]
    public void FailExportJobValidator_Valid_Passes_EmptyId_Fails()
    {
        var validator = new FailExportJobCommandValidator();
        Valid(validator, new FailExportJobCommand(Guid.NewGuid()));
        Invalid(validator, new FailExportJobCommand(Guid.Empty), "ExportJobId");
    }

    // ------------------------------------------------------------------
    // Queries.
    // ------------------------------------------------------------------

    [Fact]
    public void GetExternalSystemByIdValidator_Valid_Passes_EmptyId_Fails()
    {
        var validator = new GetExternalSystemByIdQueryValidator();
        Valid(validator, new GetExternalSystemByIdQuery(Guid.NewGuid()));
        Invalid(validator, new GetExternalSystemByIdQuery(Guid.Empty), "ExternalSystemId");
    }

    [Fact]
    public void ListExternalSystemsValidator_Valid_Passes_InvalidStatus_Fails()
    {
        var validator = new ListExternalSystemsQueryValidator();
        Valid(validator, new ListExternalSystemsQuery(new PaginationParams(1, 20), null, null));
        Invalid(validator,
            new ListExternalSystemsQuery(new PaginationParams(1, 20), null, "BROKEN"),
            "Status");
    }

    [Fact]
    public void ListExternalSystemsValidator_Valid_Passes_BadPaging_Fails()
    {
        var validator = new ListExternalSystemsQueryValidator();
        Valid(validator, new ListExternalSystemsQuery(new PaginationParams(1, 20), null, null));
        Invalid(validator,
            new ListExternalSystemsQuery(new PaginationParams(0, 20), null, null),
            "Paging.Page");
    }

    [Fact]
    public void GetIntegrationConfigByIdValidator_Valid_Passes_EmptyId_Fails()
    {
        var validator = new GetIntegrationConfigByIdQueryValidator();
        Valid(validator, new GetIntegrationConfigByIdQuery(Guid.NewGuid()));
        Invalid(validator, new GetIntegrationConfigByIdQuery(Guid.Empty), "IntegrationConfigId");
    }

    [Fact]
    public void ListIntegrationConfigsValidator_Valid_Passes_EmptySystemId_Fails()
    {
        var validator = new ListIntegrationConfigsQueryValidator();
        Valid(validator, new ListIntegrationConfigsQuery(new PaginationParams(1, 20), null, null));
        Invalid(validator,
            new ListIntegrationConfigsQuery(new PaginationParams(1, 20), Guid.Empty, null),
            "ExternalSystemId");
    }

    [Fact]
    public void GetWebhookByIdValidator_Valid_Passes_EmptyId_Fails()
    {
        var validator = new GetWebhookByIdQueryValidator();
        Valid(validator, new GetWebhookByIdQuery(Guid.NewGuid()));
        Invalid(validator, new GetWebhookByIdQuery(Guid.Empty), "WebhookId");
    }

    [Fact]
    public void ListWebhooksValidator_Valid_Passes_InvalidStatus_Fails()
    {
        var validator = new ListWebhooksQueryValidator();
        Valid(validator, new ListWebhooksQuery(new PaginationParams(1, 20), null, null, null));
        Invalid(validator,
            new ListWebhooksQuery(new PaginationParams(1, 20), null, null, "BROKEN"),
            "Status");
    }

    [Fact]
    public void GetWebhookDeliveryByIdValidator_Valid_Passes_EmptyId_Fails()
    {
        var validator = new GetWebhookDeliveryByIdQueryValidator();
        Valid(validator, new GetWebhookDeliveryByIdQuery(Guid.NewGuid()));
        Invalid(validator, new GetWebhookDeliveryByIdQuery(Guid.Empty), "WebhookDeliveryId");
    }

    [Fact]
    public void ListWebhookDeliveriesValidator_Valid_Passes_InvalidStatus_Fails()
    {
        var validator = new ListWebhookDeliveriesQueryValidator();
        Valid(validator, new ListWebhookDeliveriesQuery(new PaginationParams(1, 20), null, null));
        Invalid(validator,
            new ListWebhookDeliveriesQuery(new PaginationParams(1, 20), null, "SENT"),
            "Status");
    }

    [Fact]
    public void GetImportJobByIdValidator_Valid_Passes_EmptyId_Fails()
    {
        var validator = new GetImportJobByIdQueryValidator();
        Valid(validator, new GetImportJobByIdQuery(Guid.NewGuid()));
        Invalid(validator, new GetImportJobByIdQuery(Guid.Empty), "ImportJobId");
    }

    [Fact]
    public void ListImportJobsValidator_Valid_Passes_BadPageSize_Fails()
    {
        var validator = new ListImportJobsQueryValidator();
        Valid(validator, new ListImportJobsQuery(new PaginationParams(1, 20), null, null, null));
        Invalid(validator,
            new ListImportJobsQuery(new PaginationParams(1, 101), null, null, null),
            "Paging.PageSize");
    }

    [Fact]
    public void GetExportJobByIdValidator_Valid_Passes_EmptyId_Fails()
    {
        var validator = new GetExportJobByIdQueryValidator();
        Valid(validator, new GetExportJobByIdQuery(Guid.NewGuid()));
        Invalid(validator, new GetExportJobByIdQuery(Guid.Empty), "ExportJobId");
    }

    [Fact]
    public void ListExportJobsValidator_Valid_Passes_InvalidStatus_Fails()
    {
        var validator = new ListExportJobsQueryValidator();
        Valid(validator, new ListExportJobsQuery(new PaginationParams(1, 20), null, null));
        Invalid(validator,
            new ListExportJobsQuery(new PaginationParams(1, 20), null, "STUCK"),
            "Status");
    }
}
