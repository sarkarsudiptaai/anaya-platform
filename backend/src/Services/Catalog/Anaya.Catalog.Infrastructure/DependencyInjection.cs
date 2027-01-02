using Anaya.Catalog.Application;
using Anaya.Catalog.Application.Repositories;
using Anaya.Catalog.Infrastructure.Repositories;
using Anaya.Shared.Kernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Anaya.Catalog.Infrastructure;

/// <summary>
/// Infrastructure registrations: the DbContext (schema managed by
/// sql/02_catalog.sql, never by EF migrations), the repository implementations,
/// the unit of work (the DbContext itself, resolved scoped-from-concrete — the
/// same trick the Api already used for <c>ICatalogDbContext</c>), and the
/// outbox writer. Fails fast at startup when Jwt:SigningKey is missing or too
/// short: Catalog never mints tokens, but it validates Identity's, so a bad
/// key must stop the service while it is still wiring up, not at the first
/// authenticated request.
/// </summary>
public static class DependencyInjection
{
    public static IServiceCollection AddCatalogInfrastructure(this IServiceCollection services, IConfiguration config)
    {
        // Fail fast: a missing or too-short JWT signing key must stop the
        // service at startup, not at the first authenticated request.
        ValidateSigningKey(config["Jwt:SigningKey"]);

        // Database: the schema is managed by sql/02_catalog.sql,
        // not by EF migrations.
        services.AddDbContext<CatalogDbContext>(options =>
            options.UseNpgsql(config.GetConnectionString("Catalog")));

        // Application depends on the ICatalogDbContext / IUnitOfWork
        // abstractions; resolve them from the registered DbContext so all
        // three share one instance per scope.
        services.AddScoped<ICatalogDbContext>(sp =>
            sp.GetRequiredService<CatalogDbContext>());
        services.AddScoped<IUnitOfWork>(sp =>
            sp.GetRequiredService<CatalogDbContext>());

        services.AddScoped(typeof(IRepository<>), typeof(EfRepository<>));
        services.AddScoped<ICategoryRepository, CategoryRepository>();
        services.AddScoped<IBrandRepository, BrandRepository>();
        services.AddScoped<IUomRepository, UomRepository>();
        services.AddScoped<ISkuRepository, SkuRepository>();
        services.AddScoped<ISkuBarcodeRepository, SkuBarcodeRepository>();
        services.AddScoped<ISkuUomConversionRepository, SkuUomConversionRepository>();
        services.AddScoped<IVariantGroupRepository, VariantGroupRepository>();
        services.AddScoped<ISkuVariantRepository, SkuVariantRepository>();
        services.AddScoped<ITaxSlabRepository, TaxSlabRepository>();
        services.AddScoped<IHsnMasterRepository, HsnMasterRepository>();
        services.AddScoped<IOutboxWriter, OutboxWriter>();
        services.AddScoped<TenantDefaultsSeeder>();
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
