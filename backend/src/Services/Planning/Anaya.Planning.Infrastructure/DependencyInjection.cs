using Anaya.Planning.Application;
using Anaya.Planning.Application.Repositories;
using Anaya.Planning.Infrastructure.Repositories;
using Anaya.Shared.Kernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Anaya.Planning.Infrastructure;

/// <summary>
/// Infrastructure registrations: the DbContext (schema managed by
/// sql/14_planning.sql, never by EF migrations), the repository implementations,
/// the unit of work (the DbContext itself, resolved scoped-from-concrete — the
/// same trick Production uses for <c>IProductionDbContext</c>), the idempotent
/// inbox store, and the outbox writer. Fails fast at startup when
/// Jwt:SigningKey is missing or too short: Planning never mints tokens, but
/// it validates Identity's, so a bad key must stop the service while it is
/// still wiring up, not at the first authenticated request.
/// </summary>
public static class DependencyInjection
{
    public static IServiceCollection AddPlanningInfrastructure(this IServiceCollection services, IConfiguration config)
    {
        // Fail fast: a missing or too-short JWT signing key must stop the
        // service at startup, not at the first authenticated request.
        ValidateSigningKey(config["Jwt:SigningKey"]);

        // Database: the schema is managed by sql/14_planning.sql,
        // not by EF migrations.
        services.AddDbContext<PlanningDbContext>(options =>
            options.UseNpgsql(config.GetConnectionString("Planning")));

        // Application depends on the IPlanningDbContext / IUnitOfWork
        // abstractions; resolve them from the registered DbContext so all
        // three share one instance per scope.
        services.AddScoped<IPlanningDbContext>(sp =>
            sp.GetRequiredService<PlanningDbContext>());
        services.AddScoped<IUnitOfWork>(sp =>
            sp.GetRequiredService<PlanningDbContext>());

        services.AddScoped(typeof(IRepository<>), typeof(EfRepository<>));
        services.AddScoped<IPlanRepository, PlanRepository>();
        services.AddScoped<IForecastRepository, ForecastRepository>();
        services.AddScoped<IForecastEvaluationRepository, ForecastEvaluationRepository>();
        services.AddScoped<IReplenishmentSuggestionRepository, ReplenishmentSuggestionRepository>();
        services.AddScoped<IReplenishmentParameterRepository, ReplenishmentParameterRepository>();
        services.AddScoped<IOtbBudgetRepository, OtbBudgetRepository>();
        services.AddScoped<IAssortmentRepository, AssortmentRepository>();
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
