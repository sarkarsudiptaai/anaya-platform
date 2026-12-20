using Anaya.Procurement.Application.Cqrs;
using Anaya.Procurement.Application.Terms;
using FluentValidation;
using MediatR;
using Microsoft.Extensions.DependencyInjection;

namespace Anaya.Procurement.Application;

/// <summary>
/// Registers the Application layer: MediatR handlers, FluentValidation validators,
/// and the validation pipeline behaviour. Repository interfaces are registered in
/// Infrastructure, NOT here.
/// </summary>
public static class DependencyInjection
{
    public static IServiceCollection AddProcurementApplication(this IServiceCollection services)
    {
        services.AddMediatR(cfg =>
            cfg.RegisterServicesFromAssembly(typeof(DependencyInjection).Assembly));
        services.AddValidatorsFromAssembly(typeof(DependencyInjection).Assembly);
        services.AddTransient(typeof(IPipelineBehavior<,>), typeof(ValidationBehavior<,>));
        services.AddScoped<SupplierTermsService>();
        return services;
    }
}
