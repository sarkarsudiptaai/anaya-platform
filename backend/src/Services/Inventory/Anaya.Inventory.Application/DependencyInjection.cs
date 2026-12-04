using Anaya.Inventory.Application.Cqrs;
using Anaya.Inventory.Application.Services;
using FluentValidation;
using MediatR;
using Microsoft.Extensions.DependencyInjection;

namespace Anaya.Inventory.Application;

/// <summary>
/// Registers the Application layer: MediatR handlers, FluentValidation validators,
/// the validation pipeline behaviour, and the stock posting service. Repository
/// interfaces are registered in Infrastructure, NOT here.
/// </summary>
public static class DependencyInjection
{
    public static IServiceCollection AddInventoryApplication(this IServiceCollection services)
    {
        services.AddMediatR(cfg =>
            cfg.RegisterServicesFromAssembly(typeof(DependencyInjection).Assembly));
        services.AddValidatorsFromAssembly(typeof(DependencyInjection).Assembly);
        services.AddTransient(typeof(IPipelineBehavior<,>), typeof(ValidationBehavior<,>));
        services.AddScoped<StockPostingService>();
        return services;
    }
}
