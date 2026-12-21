using Anaya.Customer.Application.Cqrs;
using Anaya.Customer.Application.Services;
using FluentValidation;
using MediatR;
using Microsoft.Extensions.DependencyInjection;

namespace Anaya.Customer.Application;

/// <summary>
/// Registers the Application layer: MediatR handlers, FluentValidation validators,
/// the validation pipeline behaviour, and (Slice 10 Part A) the shared
/// LoyaltyPostingService + option defaults. Repository interfaces and the
/// config-bound options are registered in Infrastructure (last registration
/// wins for the options singletons).
/// </summary>
public static class DependencyInjection
{
    public static IServiceCollection AddCustomerApplication(this IServiceCollection services)
    {
        services.AddMediatR(cfg =>
            cfg.RegisterServicesFromAssembly(typeof(DependencyInjection).Assembly));
        services.AddValidatorsFromAssembly(typeof(DependencyInjection).Assembly);
        services.AddTransient(typeof(IPipelineBehavior<,>), typeof(ValidationBehavior<,>));
        services.AddSingleton(new CustomerIdentityOptions());
        services.AddSingleton(new LoyaltyOptions());
        services.AddSingleton(new StorefrontOptions());
        services.AddScoped<LoyaltyPostingService>();
        return services;
    }
}
