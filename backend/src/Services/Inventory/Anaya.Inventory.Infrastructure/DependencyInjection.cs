using Anaya.Inventory.Application;
using Anaya.Inventory.Application.Repositories;
using Anaya.Inventory.Infrastructure.Repositories;
using Anaya.Shared.Kernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Anaya.Inventory.Infrastructure;

/// <summary>
/// Infrastructure registrations: the DbContext (schema managed by
/// sql/06_inventory.sql, never by EF migrations), the repository implementations,
/// the unit of work (the DbContext itself, resolved scoped-from-concrete — the
/// same trick Production uses for <c>IProductionDbContext</c>), the idempotent
/// inbox store, and the outbox writer. Fails fast at startup when
/// Jwt:SigningKey is missing or too short: Inventory never mints tokens, but
/// it validates Identity's, so a bad key must stop the service while it is
/// still wiring up, not at the first authenticated request.
/// </summary>
public static class DependencyInjection
{
    public static IServiceCollection AddInventoryInfrastructure(this IServiceCollection services, IConfiguration config)
    {
        // Fail fast: a missing or too-short JWT signing key must stop the
        // service at startup, not at the first authenticated request.
        ValidateSigningKey(config["Jwt:SigningKey"]);

        // Database: the schema is managed by sql/06_inventory.sql,
        // not by EF migrations.
        services.AddDbContext<InventoryDbContext>(options =>
            options.UseNpgsql(config.GetConnectionString("Inventory")));

        // Application depends on the IInventoryDbContext / IUnitOfWork
        // abstractions; resolve them from the registered DbContext so all
        // three share one instance per scope.
        services.AddScoped<IInventoryDbContext>(sp =>
            sp.GetRequiredService<InventoryDbContext>());
        services.AddScoped<IUnitOfWork>(sp =>
            sp.GetRequiredService<InventoryDbContext>());

        services.AddScoped(typeof(IRepository<>), typeof(EfRepository<>));
        services.AddScoped<IBatchRepository, BatchRepository>();
        services.AddScoped<IInventoryLedgerRepository, InventoryLedgerRepository>();
        services.AddScoped<IStockBalanceRepository, StockBalanceRepository>();
        services.AddScoped<IStockReservationRepository, StockReservationRepository>();
        services.AddScoped<IStockAllocationRepository, StockAllocationRepository>();
        services.AddScoped<IStockAdjustmentRepository, StockAdjustmentRepository>();
        services.AddScoped<ICycleCountRepository, CycleCountRepository>();
        services.AddScoped<ICycleCountLineRepository, CycleCountLineRepository>();
        services.AddScoped<IReasonCodeRepository, ReasonCodeRepository>();
        services.AddScoped<IBatchBalanceRepository, BatchBalanceRepository>();
        services.AddScoped<IStockValuationRepository, StockValuationRepository>();
        services.AddScoped<ICogsSnapshotRepository, CogsSnapshotRepository>();
        services.AddScoped<IAllocationPolicyRepository, AllocationPolicyRepository>();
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
