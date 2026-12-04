using Anaya.Orders.Application;
using Anaya.Orders.Application.Repositories;
using Anaya.Orders.Infrastructure.Repositories;
using Anaya.Shared.Kernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Anaya.Orders.Infrastructure;

/// <summary>
/// Infrastructure registrations: the DbContext (schema managed by
/// sql/09_orders.sql, never by EF migrations), the repository implementations,
/// the unit of work (the DbContext itself, resolved scoped-from-concrete — the
/// same trick Production uses for <c>IProductionDbContext</c>), the idempotent
/// inbox store, and the outbox writer. Fails fast at startup when
/// Jwt:SigningKey is missing or too short: Orders never mints tokens, but
/// it validates Identity's, so a bad key must stop the service while it is
/// still wiring up, not at the first authenticated request.
/// </summary>
public static class DependencyInjection
{
    public static IServiceCollection AddOrdersInfrastructure(this IServiceCollection services, IConfiguration config)
    {
        // Fail fast: a missing or too-short JWT signing key must stop the
        // service at startup, not at the first authenticated request.
        ValidateSigningKey(config["Jwt:SigningKey"]);

        // Database: the schema is managed by sql/09_orders.sql,
        // not by EF migrations.
        services.AddDbContext<OrdersDbContext>(options =>
            options.UseNpgsql(config.GetConnectionString("Orders")));

        // Application depends on the IOrdersDbContext / IUnitOfWork
        // abstractions; resolve them from the registered DbContext so all
        // three share one instance per scope.
        services.AddScoped<IOrdersDbContext>(sp =>
            sp.GetRequiredService<OrdersDbContext>());
        services.AddScoped<IUnitOfWork>(sp =>
            sp.GetRequiredService<OrdersDbContext>());

        services.AddScoped(typeof(IRepository<>), typeof(EfRepository<>));
        services.AddScoped<IChannelRepository, ChannelRepository>();
        services.AddScoped<IB2bCustomerRepository, B2bCustomerRepository>();
        services.AddScoped<IOrderRepository, OrderRepository>();
        services.AddScoped<IOrderLineRepository, OrderLineRepository>();
        services.AddScoped<ICreditCheckRepository, CreditCheckRepository>();
        services.AddScoped<IFulfilmentRepository, FulfilmentRepository>();
        services.AddScoped<IFulfilmentLineRepository, FulfilmentLineRepository>();
        services.AddScoped<IDeliveryRepository, DeliveryRepository>();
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
