using Anaya.Integration.Domain;

namespace Anaya.Integration.Application.Repositories;

public interface IExternalSystemRepository : IRepository<ExternalSystem>
{
}

public interface IIntegrationConfigRepository : IRepository<IntegrationConfig>
{
}

public interface IWebhookRepository : IRepository<Webhook>
{
}

public interface IWebhookDeliveryRepository : IRepository<WebhookDelivery>
{
}

public interface IImportJobRepository : IRepository<ImportJob>
{
}

public interface IExportJobRepository : IRepository<ExportJob>
{
}

public interface IWebhookDeliveryAttemptRepository : IRepository<WebhookDeliveryAttempt> { }
public interface IImportJobRowRepository : IRepository<ImportJobRow> { }
