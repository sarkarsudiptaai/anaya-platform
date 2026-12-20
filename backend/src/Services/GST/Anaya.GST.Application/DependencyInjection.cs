using Anaya.GST.Application.Books;
using Anaya.GST.Application.Consumers;
using Anaya.GST.Application.Cqrs;
using FluentValidation;
using MediatR;
using Microsoft.Extensions.DependencyInjection;

namespace Anaya.GST.Application;

/// <summary>
/// Registers the Application layer: MediatR handlers, FluentValidation validators,
/// and the validation pipeline behaviour. Repository interfaces are registered
/// in Infrastructure, NOT here. GST has no application service — the ITC cap
/// rule lives in the claim handler (with the ledger/claim totals read through
/// the aggregate repositories), and each lifecycle transition lives in its own
/// handler.
/// </summary>
public static class DependencyInjection
{
    public static IServiceCollection AddGstApplication(this IServiceCollection services)
    {
        services.AddMediatR(cfg =>
            cfg.RegisterServicesFromAssembly(typeof(DependencyInjection).Assembly));
        services.AddValidatorsFromAssembly(typeof(DependencyInjection).Assembly);
        services.AddTransient(typeof(IPipelineBehavior<,>), typeof(ValidationBehavior<,>));
        // Slice 12 GST books + consumers + placeholder e-invoice provider.
        services.AddScoped<GstBooksService>();
        services.AddScoped<GstConsumers>();
        services.AddSingleton<IEInvoiceProvider, NotConfiguredEInvoiceProvider>();
        return services;
    }
}
