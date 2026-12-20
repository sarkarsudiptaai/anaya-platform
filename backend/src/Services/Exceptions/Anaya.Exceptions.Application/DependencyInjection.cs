using Anaya.Exceptions.Application.Cqrs;
using Anaya.Exceptions.Application.Engines;
using FluentValidation;
using MediatR;
using Microsoft.Extensions.DependencyInjection;

namespace Anaya.Exceptions.Application;

/// <summary>
/// Registers the Application layer: MediatR handlers, FluentValidation validators,
/// and the validation pipeline behaviour. Repository interfaces are registered
/// in Infrastructure, NOT here. Exceptions has no application service — each
/// lifecycle transition lives in its own handler, and the human-approval
/// rule (a recommendation never applies itself) lives in the recommendation
/// handlers, which only move a recommendation on a person's decision.
/// </summary>
public static class DependencyInjection
{
    public static IServiceCollection AddExceptionsApplication(this IServiceCollection services)
    {
        services.AddMediatR(cfg =>
            cfg.RegisterServicesFromAssembly(typeof(DependencyInjection).Assembly));
        services.AddValidatorsFromAssembly(typeof(DependencyInjection).Assembly);
        services.AddTransient(typeof(IPipelineBehavior<,>), typeof(ValidationBehavior<,>));
        services.AddScoped<ExceptionsEnginesService>();
        return services;
    }
}
