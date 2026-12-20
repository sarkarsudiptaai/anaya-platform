using Anaya.Pricing.Application;
using Anaya.Pricing.Domain;
using Anaya.Shared.Kernel;
using Microsoft.Extensions.DependencyInjection;

namespace Anaya.Pricing.Infrastructure;

/// <summary>
/// Registers Infrastructure: DbContext, UnitOfWork (the DbContext itself,
/// like Identity), repositories, outbox writer, inbox store. Hosted workers
/// (outbox relay, CatalogSkuCreated consumer) stay in Program.cs.
/// </summary>
public static class DependencyInjection
{
    public static IServiceCollection AddPricingInfrastructure(this IServiceCollection services)
    {
        services.AddScoped<IPriceListRepository, EfPriceListRepository>();
        services.AddScoped<IPriceListItemRepository, EfPriceListItemRepository>();
        services.AddScoped<IDiscountRuleRepository, EfDiscountRuleRepository>();
        services.AddScoped<IPromotionRepository, EfPromotionRepository>();
        services.AddScoped<IPromotionSkuRepository, EfPromotionSkuRepository>();
        services.AddScoped<IPriceChangeRequestRepository, EfPriceChangeRequestRepository>();
        services.AddScoped<IPricingRuleRepository, EfPricingRuleRepository>();
        services.AddScoped<IPriceHistoryRepository, EfPriceHistoryRepository>();
        services.AddScoped<IPricingUnitOfWork>(sp => sp.GetRequiredService<PricingDbContext>());
        services.AddScoped<IOutboxWriter, PricingOutboxWriter>();
        services.AddScoped<IInboxStore, EfInboxStore>();
        return services;
    }
}
