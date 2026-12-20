using Anaya.Integration.Domain;
using Anaya.Shared.Kernel;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Integration.Application;

/// <summary>
/// The slice of the Integration DbContext the application services need.
/// Defined here (not in Infrastructure) so Application never references Infrastructure:
/// the concrete <c>IntegrationDbContext</c> implements this interface, and an
/// Application -&gt; Infrastructure project reference would be circular.
/// </summary>
public interface IIntegrationDbContext
{
    DbSet<ExternalSystem> ExternalSystems { get; }
    DbSet<IntegrationConfig> IntegrationConfigs { get; }
    DbSet<Webhook> Webhooks { get; }
    DbSet<WebhookDelivery> WebhookDeliveries { get; }
    DbSet<ImportJob> ImportJobs { get; }
    DbSet<ExportJob> ExportJobs { get; }
    DbSet<WebhookDeliveryAttempt> WebhookDeliveryAttempts { get; }
    DbSet<ImportJobRow> ImportJobRows { get; }
    DbSet<OutboxEvent> OutboxEvents { get; }
    DbSet<InboxEvent> InboxEvents { get; }

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}
