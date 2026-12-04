using Anaya.Integration.Application.Cqrs;
using FluentValidation;
using MediatR;
using Microsoft.Extensions.DependencyInjection;

namespace Anaya.Integration.Application;

/// <summary>
/// Registers the Application layer: MediatR handlers, FluentValidation validators,
/// and the validation pipeline behaviour. Repository interfaces are registered
/// in Infrastructure, NOT here. Integration has no application service — each
/// lifecycle transition lives in its own handler, and the placeholder rule
/// (no live vendor call, deliveries recorded as reported) lives in the
/// webhook-delivery handlers, which only move a delivery on a reported outcome.
/// </summary>
public static class DependencyInjection
{
    public static IServiceCollection AddIntegrationApplication(this IServiceCollection services)
    {
        services.AddMediatR(cfg =>
            cfg.RegisterServicesFromAssembly(typeof(DependencyInjection).Assembly));
        services.AddValidatorsFromAssembly(typeof(DependencyInjection).Assembly);
        services.AddTransient(typeof(IPipelineBehavior<,>), typeof(ValidationBehavior<,>));
        return services;
    }
}
