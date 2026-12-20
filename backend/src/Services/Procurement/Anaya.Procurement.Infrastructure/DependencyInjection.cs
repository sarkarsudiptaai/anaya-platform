using Anaya.Procurement.Application;
using Anaya.Procurement.Application.Repositories;
using Anaya.Procurement.Infrastructure.Repositories;
using Anaya.Shared.Kernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Anaya.Procurement.Infrastructure;

/// <summary>
/// Infrastructure registrations: the DbContext (schema managed by
/// sql/04_procurement.sql, never by EF migrations), the repository implementations,
/// the unit of work (the DbContext itself, resolved scoped-from-concrete — the
/// same trick Catalog uses for <c>ICatalogDbContext</c>), and the
/// outbox writer. Fails fast at startup when Jwt:SigningKey is missing or too
/// short: Procurement never mints tokens, but it validates Identity's, so a bad
/// key must stop the service while it is still wiring up, not at the first
/// authenticated request.
/// </summary>
public static class DependencyInjection
{
    public static IServiceCollection AddProcurementInfrastructure(this IServiceCollection services, IConfiguration config)
    {
        // Fail fast: a missing or too-short JWT signing key must stop the
        // service at startup, not at the first authenticated request.
        ValidateSigningKey(config["Jwt:SigningKey"]);

        // Database: the schema is managed by sql/04_procurement.sql,
        // not by EF migrations.
        services.AddDbContext<ProcurementDbContext>(options =>
            options.UseNpgsql(config.GetConnectionString("Procurement")));

        // Application depends on the IProcurementDbContext / IUnitOfWork
        // abstractions; resolve them from the registered DbContext so all
        // three share one instance per scope.
        services.AddScoped<IProcurementDbContext>(sp =>
            sp.GetRequiredService<ProcurementDbContext>());
        services.AddScoped<IUnitOfWork>(sp =>
            sp.GetRequiredService<ProcurementDbContext>());

        services.AddScoped(typeof(IRepository<>), typeof(EfRepository<>));
        services.AddScoped<ISupplierRepository, SupplierRepository>();
        services.AddScoped<IPurchaseOrderRepository, PurchaseOrderRepository>();
        services.AddScoped<IPurchaseOrderLineRepository, PurchaseOrderLineRepository>();
        services.AddScoped<IGoodsReceiptRepository, GoodsReceiptRepository>();
        services.AddScoped<IGoodsReceiptLineRepository, GoodsReceiptLineRepository>();
        services.AddScoped<ISupplierInvoiceRepository, SupplierInvoiceRepository>();
        services.AddScoped<IThreeWayMatchRepository, ThreeWayMatchRepository>();
        services.AddScoped<ISupplierReturnRepository, SupplierReturnRepository>();
        services.AddScoped<IInboxStore, EfInboxStore>();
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
