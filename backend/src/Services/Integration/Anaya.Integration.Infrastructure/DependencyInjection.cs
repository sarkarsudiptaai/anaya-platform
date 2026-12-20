using Anaya.Integration.Application;
using Anaya.Integration.Application.Repositories;
using Anaya.Integration.Application.Services;
using Anaya.Integration.Infrastructure.Repositories;
using Anaya.Integration.Infrastructure.Services;
using Anaya.Shared.Kernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Anaya.Integration.Infrastructure;

/// <summary>
/// Infrastructure registrations: the DbContext (schema managed by
/// sql/16_integration.sql, never by EF migrations), the repository implementations,
/// the unit of work (the DbContext itself, resolved scoped-from-concrete — the
/// same trick Production uses for <c>IProductionDbContext</c>), the idempotent
/// inbox store, the outbox writer, and the webhook dispatcher. Fails fast at
/// startup when Jwt:SigningKey is missing or too short: Integration never mints
/// tokens, but it validates Identity's, so a bad key must stop the service while
/// it is still wiring up, not at the first authenticated request.
///
/// Webhook dispatch is a swappable interface (<see cref="IWebhookDispatcher"/>)
/// with a log-only default (<see cref="LogOnlyWebhookDispatcher"/>): external
/// integrations stay placeholders (Babi, 2026-12-04) — no live vendor calls,
/// no live HTTP call to any external system is made from this service. A real
/// dispatcher is a new implementation of the same interface + config; nothing
/// else changes.
/// </summary>
public static class DependencyInjection
{
    public static IServiceCollection AddIntegrationInfrastructure(this IServiceCollection services, IConfiguration config)
    {
        // Fail fast: a missing or too-short JWT signing key must stop the
        // service at startup, not at the first authenticated request.
        ValidateSigningKey(config["Jwt:SigningKey"]);

        // Database: the schema is managed by sql/16_integration.sql,
        // not by EF migrations.
        services.AddDbContext<IntegrationDbContext>(options =>
            options.UseNpgsql(config.GetConnectionString("Integration")));

        // Application depends on the IIntegrationDbContext / IUnitOfWork
        // abstractions; resolve them from the registered DbContext so all
        // three share one instance per scope.
        services.AddScoped<IIntegrationDbContext>(sp =>
            sp.GetRequiredService<IntegrationDbContext>());
        services.AddScoped<IUnitOfWork>(sp =>
            sp.GetRequiredService<IntegrationDbContext>());

        services.AddScoped(typeof(IRepository<>), typeof(EfRepository<>));
        services.AddScoped<IExternalSystemRepository, ExternalSystemRepository>();
        services.AddScoped<IIntegrationConfigRepository, IntegrationConfigRepository>();
        services.AddScoped<IWebhookRepository, WebhookRepository>();
        services.AddScoped<IWebhookDeliveryRepository, WebhookDeliveryRepository>();
        services.AddScoped<IImportJobRepository, ImportJobRepository>();
        services.AddScoped<IExportJobRepository, ExportJobRepository>();
        services.AddScoped<IInboxStore, EfInboxStore>();
        services.AddScoped<IOutboxWriter, OutboxWriter>();
        services.AddScoped<IWebhookDispatcher, LogOnlyWebhookDispatcher>();
        // Slice 14 (E15): dispatcher transport (config-gated), secret
        // resolver, ops service, typed adapters (NOT_CONFIGURED defaults —
        // no vendor frozen, no live call), new repositories.
        services.AddHttpClient("anaya-webhooks");
        services.AddScoped<IWebhookTransport, HttpWebhookTransport>();
        services.AddScoped<IWebhookSecretResolver, ConfigWebhookSecretResolver>();
        services.AddScoped<IntegrationOpsService>();
        services.AddScoped<IWebhookDeliveryAttemptRepository, WebhookDeliveryAttemptRepository>();
        services.AddScoped<IImportJobRowRepository, ImportJobRowRepository>();
        services.AddScoped<IPaymentGatewayAdapter, NotConfiguredPaymentAdapter>();
        services.AddScoped<IMarketplaceAdapter, NotConfiguredMarketplaceAdapter>();
        services.AddScoped<ILogisticsAdapter, NotConfiguredLogisticsAdapter>();
        services.AddScoped<IEInvoiceAdapter, NotConfiguredEInvoiceAdapter>();
        services.AddScoped<IBankAdapter, NotConfiguredBankAdapter>();
        services.AddScoped<ISsoAdapter, NotConfiguredSsoAdapter>();
        services.AddScoped<IImportExportAdapter, NotConfiguredImportExportAdapter>();
        return services;
    }

    private static string ValidateSigningKey(string? key)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            throw new InvalidOperationException(
                "Jwt:SigningKey is not configured. Set it from environment/config — never commit a real key.");
        }

        if (key.Length < 32)
        {
            throw new InvalidOperationException(
                "Jwt:SigningKey must be at least 32 characters for HMAC-SHA256.");
        }

        return key;
    }
}
