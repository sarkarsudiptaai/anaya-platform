using Anaya.Integration.Application.Repositories;
using Anaya.Integration.Domain;

namespace Anaya.Integration.Infrastructure.Repositories;

/// <summary>Aggregate repository for ExternalSystems.</summary>
public sealed class ExternalSystemRepository : EfRepository<ExternalSystem>, IExternalSystemRepository
{
    public ExternalSystemRepository(IntegrationDbContext db)
        : base(db)
    {
    }
}

/// <summary>Aggregate repository for IntegrationConfigs.</summary>
public sealed class IntegrationConfigRepository : EfRepository<IntegrationConfig>, IIntegrationConfigRepository
{
    public IntegrationConfigRepository(IntegrationDbContext db)
        : base(db)
    {
    }
}

/// <summary>Aggregate repository for Webhooks.</summary>
public sealed class WebhookRepository : EfRepository<Webhook>, IWebhookRepository
{
    public WebhookRepository(IntegrationDbContext db)
        : base(db)
    {
    }
}

/// <summary>Aggregate repository for WebhookDeliveries.</summary>
public sealed class WebhookDeliveryRepository : EfRepository<WebhookDelivery>, IWebhookDeliveryRepository
{
    public WebhookDeliveryRepository(IntegrationDbContext db)
        : base(db)
    {
    }
}

/// <summary>Aggregate repository for ImportJobs.</summary>
public sealed class ImportJobRepository : EfRepository<ImportJob>, IImportJobRepository
{
    public ImportJobRepository(IntegrationDbContext db)
        : base(db)
    {
    }
}

/// <summary>Aggregate repository for ExportJobs.</summary>
public sealed class ExportJobRepository : EfRepository<ExportJob>, IExportJobRepository
{
    public ExportJobRepository(IntegrationDbContext db)
        : base(db)
    {
    }
}

/// <summary>Slice 14 dispatcher receipts.</summary>
public sealed class WebhookDeliveryAttemptRepository : EfRepository<WebhookDeliveryAttempt>, IWebhookDeliveryAttemptRepository
{
    public WebhookDeliveryAttemptRepository(IntegrationDbContext db) : base(db) { }
}

/// <summary>Slice 14 import staging rows.</summary>
public sealed class ImportJobRowRepository : EfRepository<ImportJobRow>, IImportJobRowRepository
{
    public ImportJobRowRepository(IntegrationDbContext db) : base(db) { }
}
