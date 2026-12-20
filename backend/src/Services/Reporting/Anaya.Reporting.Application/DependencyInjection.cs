using Anaya.Reporting.Application.Cqrs;
using Anaya.Reporting.Application.Engines;
using Anaya.Reporting.Application.Services;
using FluentValidation;
using MediatR;
using Microsoft.Extensions.DependencyInjection;

namespace Anaya.Reporting.Application;

/// <summary>
/// Registers the Application layer: MediatR handlers, FluentValidation validators,
/// the validation pipeline behaviour, and the application services
/// (<see cref="KpiValueUpdater"/> and <see cref="DefinitionSeeder"/>).
/// Repository interfaces are registered in Infrastructure, NOT here.
/// </summary>
public static class DependencyInjection
{
    public static IServiceCollection AddReportingApplication(this IServiceCollection services)
    {
        services.AddMediatR(cfg =>
            cfg.RegisterServicesFromAssembly(typeof(DependencyInjection).Assembly));
        services.AddValidatorsFromAssembly(typeof(DependencyInjection).Assembly);
        services.AddTransient(typeof(IPipelineBehavior<,>), typeof(ValidationBehavior<,>));
        services.AddScoped<KpiValueUpdater>();
        services.AddScoped<DefinitionSeeder>();
        services.AddScoped<ReportingEnginesService>();
        return services;
    }
}
