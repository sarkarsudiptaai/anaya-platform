using Anaya.Returns.Application;
using Anaya.Returns.Application.Repositories;
using Anaya.Returns.Infrastructure.Repositories;
using Anaya.Shared.Kernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Anaya.Returns.Infrastructure;

/// <summary>
/// Infrastructure registrations: the DbContext (schema managed by
/// sql/10_returns.sql, never by EF migrations), the repository implementations,
/// the unit of work (the DbContext itself, resolved scoped-from-concrete — the
/// same trick Production uses for <c>IProductionDbContext</c>), the idempotent
/// inbox store, and the outbox writer. Fails fast at startup when
/// Jwt:SigningKey is missing or too short: Returns never mints tokens, but
/// it validates Identity's, so a bad key must stop the service while it is
/// still wiring up, not at the first authenticated request.
/// </summary>
public static class DependencyInjection
{
    public static IServiceCollection AddReturnsInfrastructure(this IServiceCollection services, IConfiguration config)
    {
        // Fail fast: a missing or too-short JWT signing key must stop the
        // service at startup, not at the first authenticated request.
        ValidateSigningKey(config["Jwt:SigningKey"]);

        // Database: the schema is managed by sql/10_returns.sql,
        // not by EF migrations.
        services.AddDbContext<ReturnsDbContext>(options =>
            options.UseNpgsql(config.GetConnectionString("Returns")));

        // Application depends on the IReturnsDbContext / IUnitOfWork
        // abstractions; resolve them from the registered DbContext so all
        // three share one instance per scope.
        services.AddScoped<IReturnsDbContext>(sp =>
            sp.GetRequiredService<ReturnsDbContext>());
        services.AddScoped<IUnitOfWork>(sp =>
            sp.GetRequiredService<ReturnsDbContext>());

        services.AddScoped(typeof(IRepository<>), typeof(EfRepository<>));
        services.AddScoped<IReturnRepository, ReturnRepository>();
        services.AddScoped<IReturnLineRepository, ReturnLineRepository>();
        services.AddScoped<IInspectionRepository, InspectionRepository>();
        services.AddScoped<IRefundRepository, RefundRepository>();
        services.AddScoped<IExchangeRepository, ExchangeRepository>();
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
