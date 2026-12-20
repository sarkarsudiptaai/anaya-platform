using Anaya.Finance.Application.Books;
using Anaya.Finance.Application.Consumers;
using Anaya.Finance.Application.Cqrs;
using Anaya.Finance.Application.Services;
using FluentValidation;
using MediatR;
using Microsoft.Extensions.DependencyInjection;

namespace Anaya.Finance.Application;

/// <summary>
/// Registers the Application layer: MediatR handlers, FluentValidation validators,
/// and the validation pipeline behaviour. Repository interfaces are registered
/// in Infrastructure, NOT here. Finance has no application service — the
/// balance rule lives in the journal-entry handlers (with the shared line
/// reads in JournalHelpers), and the payable/receivable status recomputation
/// lives in the payment handler.
/// </summary>
public static class DependencyInjection
{
    public static IServiceCollection AddFinanceApplication(this IServiceCollection services)
    {
        services.AddMediatR(cfg =>
            cfg.RegisterServicesFromAssembly(typeof(DependencyInjection).Assembly));
        services.AddValidatorsFromAssembly(typeof(DependencyInjection).Assembly);
        services.AddTransient(typeof(IPipelineBehavior<,>), typeof(ValidationBehavior<,>));
        // Slice 12 simple traditional books.
        services.AddScoped<FinancePostingService>();
        services.AddScoped<FinanceConsumers>();
        services.AddScoped<BooksService>();
        return services;
    }
}
