using Anaya.Production.Application;
using Anaya.Production.Application.Repositories;
using Anaya.Production.Infrastructure.Repositories;
using Anaya.Shared.Kernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Anaya.Production.Infrastructure;

/// <summary>
/// Infrastructure registrations: the DbContext (schema managed by
/// sql/05_production.sql, never by EF migrations), the repository implementations,
/// the unit of work (the DbContext itself, resolved scoped-from-concrete — the
/// same trick Procurement uses for <c>IProcurementDbContext</c>), and the
/// outbox writer. Fails fast at startup when Jwt:SigningKey is missing or too
/// short: Production never mints tokens, but it validates Identity's, so a bad
/// key must stop the service while it is still wiring up, not at the first
/// authenticated request.
/// </summary>
public static class DependencyInjection
{
    public static IServiceCollection AddProductionInfrastructure(this IServiceCollection services, IConfiguration config)
    {
        // Fail fast: a missing or too-short JWT signing key must stop the
        // service at startup, not at the first authenticated request.
        ValidateSigningKey(config["Jwt:SigningKey"]);

        // Database: the schema is managed by sql/05_production.sql,
        // not by EF migrations.
        services.AddDbContext<ProductionDbContext>(options =>
            options.UseNpgsql(config.GetConnectionString("Production")));

        // Application depends on the IProductionDbContext / IUnitOfWork
        // abstractions; resolve them from the registered DbContext so all
        // three share one instance per scope.
        services.AddScoped<IProductionDbContext>(sp =>
            sp.GetRequiredService<ProductionDbContext>());
        services.AddScoped<IUnitOfWork>(sp =>
            sp.GetRequiredService<ProductionDbContext>());

        services.AddScoped(typeof(IRepository<>), typeof(EfRepository<>));
        services.AddScoped<IBomRepository, BomRepository>();
        services.AddScoped<IBomLineRepository, BomLineRepository>();
        services.AddScoped<IWorkCentreRepository, WorkCentreRepository>();
        services.AddScoped<IWorkOrderRepository, WorkOrderRepository>();
        services.AddScoped<IRawMaterialIssueRepository, RawMaterialIssueRepository>();
        services.AddScoped<IProductionReceiptRepository, ProductionReceiptRepository>();
        services.AddScoped<IQcInspectionRepository, QcInspectionRepository>();
        services.AddScoped<IByProductRepository, ByProductRepository>();
        services.AddScoped<IScrapRecordRepository, ScrapRecordRepository>();
        services.AddScoped<ISubcontractorRepository, SubcontractorRepository>();
        services.AddScoped<ISubcontractOrderRepository, SubcontractOrderRepository>();
        services.AddScoped<IProductionCostRepository, ProductionCostRepository>();
        services.AddScoped<IOutboxWriter, OutboxWriter>();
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
