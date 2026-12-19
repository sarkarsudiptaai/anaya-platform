using Anaya.Pos.Application.Cqrs;
using FluentValidation;
using MediatR;
using Microsoft.Extensions.DependencyInjection;

namespace Anaya.Pos.Application;

/// <summary>
/// Registers the Application layer: MediatR handlers, FluentValidation validators,
/// and the validation pipeline behaviour. Repository interfaces are registered
/// in Infrastructure, NOT here. POS has no application service — it owns no
/// stock quantities and no pricing, so there is no posting or pricing service
/// to register; the close handler computes expected cash from the sale
/// repositories directly.
/// </summary>
public static class DependencyInjection
{
    public static IServiceCollection AddPosApplication(this IServiceCollection services)
    {
        services.AddMediatR(cfg =>
            cfg.RegisterServicesFromAssembly(typeof(DependencyInjection).Assembly));
        services.AddValidatorsFromAssembly(typeof(DependencyInjection).Assembly);
        services.AddTransient(typeof(IPipelineBehavior<,>), typeof(ValidationBehavior<,>));
        services.AddTransient(typeof(IPipelineBehavior<,>), typeof(ConcurrencyBehavior<,>));
        services.AddSingleton(TimeProvider.System);
        return services;
    }
}
