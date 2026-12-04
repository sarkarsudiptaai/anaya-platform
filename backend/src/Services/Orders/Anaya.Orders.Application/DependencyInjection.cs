using Anaya.Orders.Application.Cqrs;
using FluentValidation;
using MediatR;
using Microsoft.Extensions.DependencyInjection;

namespace Anaya.Orders.Application;

/// <summary>
/// Registers the Application layer: MediatR handlers, FluentValidation validators,
/// and the validation pipeline behaviour. Repository interfaces are registered
/// in Infrastructure, NOT here. Orders has no application service — it owns no
/// stock quantities and no pricing, so there is no posting or pricing service
/// to register; the credit gate and the fulfilment guards live in the handlers.
/// </summary>
public static class DependencyInjection
{
    public static IServiceCollection AddOrdersApplication(this IServiceCollection services)
    {
        services.AddMediatR(cfg =>
            cfg.RegisterServicesFromAssembly(typeof(DependencyInjection).Assembly));
        services.AddValidatorsFromAssembly(typeof(DependencyInjection).Assembly);
        services.AddTransient(typeof(IPipelineBehavior<,>), typeof(ValidationBehavior<,>));
        return services;
    }
}
