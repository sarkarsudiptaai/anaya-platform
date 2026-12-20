using Anaya.Planning.Application.Cqrs;
using Anaya.Planning.Application.Engines;
using FluentValidation;
using MediatR;
using Microsoft.Extensions.DependencyInjection;

namespace Anaya.Planning.Application;

/// <summary>
/// Registers the Application layer: MediatR handlers, FluentValidation validators,
/// and the validation pipeline behaviour. Repository interfaces are registered
/// in Infrastructure, NOT here. Planning has no application service — the
/// "once evaluated, not edited" guard for forecasts lives in the forecast
/// handlers (with the evaluation existence read through the aggregate
/// repository), and each lifecycle transition lives in its own handler.
/// </summary>
public static class DependencyInjection
{
    public static IServiceCollection AddPlanningApplication(this IServiceCollection services)
    {
        services.AddMediatR(cfg =>
            cfg.RegisterServicesFromAssembly(typeof(DependencyInjection).Assembly));
        services.AddValidatorsFromAssembly(typeof(DependencyInjection).Assembly);
        services.AddTransient(typeof(IPipelineBehavior<,>), typeof(ValidationBehavior<,>));
        services.AddScoped<PlanningEnginesService>();
        return services;
    }
}
