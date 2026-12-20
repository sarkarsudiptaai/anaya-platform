using Anaya.Reporting.Application;
using Anaya.Reporting.Application.Repositories;
using Anaya.Reporting.Infrastructure.Repositories;
using Anaya.Shared.Kernel;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Driver;

namespace Anaya.Reporting.Infrastructure;

/// <summary>
/// Infrastructure registrations: the Mongo client and the reporting data
/// store (database <c>anaya_reporting</c> — no SQL, no migrations, the
/// collections are the schema), the repository implementations, the unit
/// of work (the data store itself — SaveChangesAsync is a no-op, each
/// repository call is already its own write, spec §5), the idempotent
/// inbox store, and the outbox writer. Fails fast at startup when
/// Jwt:SigningKey is missing or too short: Reporting never mints tokens,
/// but it validates Identity's, so a bad key must stop the service while
/// it is still wiring up, not at the first authenticated request.
/// </summary>
public static class DependencyInjection
{
    public static IServiceCollection AddReportingInfrastructure(this IServiceCollection services, IConfiguration config)
    {
        // Fail fast: a missing or too-short JWT signing key must stop the
        // service at startup, not at the first authenticated request.
        ValidateSigningKey(config["Jwt:SigningKey"]);

        // Mongo: one client for the process (thread-safe, pooled), one
        // database for the service. The connection string comes from
        // ConnectionStrings:Reporting (mongodb://localhost:27017/anaya_reporting
        // in Development, mongodb://mongodb:27017/anaya_reporting in compose).
        services.AddSingleton<IMongoClient>(sp => new MongoClient(
            config.GetConnectionString("Reporting") ?? "mongodb://localhost:27017/anaya_reporting"));

        // Application depends on the IReportingDbContext / IUnitOfWork
        // abstractions; resolve them from the registered data store so all
        // three share one instance per scope.
        services.AddScoped<ReportingDbContext>();
        services.AddScoped<IReportingDbContext>(sp =>
            sp.GetRequiredService<ReportingDbContext>());
        services.AddScoped<IUnitOfWork>(sp =>
            sp.GetRequiredService<ReportingDbContext>());

        services.AddScoped(typeof(IRepository<>), typeof(MongoRepository<>));
        services.AddScoped<IKpiDefinitionRepository, KpiDefinitionRepository>();
        services.AddScoped<IReportDefinitionRepository, ReportDefinitionRepository>();
        services.AddScoped<IKpiValueRepository, KpiValueRepository>();
        services.AddScoped<IReportSnapshotRepository, ReportSnapshotRepository>();
        services.AddScoped<IDashboardRepository, DashboardRepository>();
        services.AddScoped<IDashletRepository, DashletRepository>();
        services.AddScoped<ITenantKpiDefinitionRepository, TenantKpiDefinitionRepository>();
        services.AddScoped<IReportScheduleRepository, ReportScheduleRepository>();
        services.AddScoped<IInboxStore, MongoInboxStore>();
        services.AddScoped<IOutboxWriter, OutboxWriter>();

        // Creates the Mongo indexes in the background; never blocks startup.
        services.AddHostedService<ReportingIndexInitializer>();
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
