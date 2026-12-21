using Anaya.Orders.Application;
using Anaya.Orders.Application.Repositories;
using Anaya.Orders.Application.Services;
using Anaya.Orders.Infrastructure.Repositories;
using Anaya.Shared.Kernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Anaya.Orders.Infrastructure;

/// <summary>
/// Infrastructure registrations: the DbContext (schema managed by
/// sql/09_orders.sql, never by EF migrations), the repository implementations,
/// the unit of work (the DbContext itself, resolved scoped-from-concrete — the
/// same trick Production uses for <c>IProductionDbContext</c>), the idempotent
/// inbox store, and the outbox writer. Fails fast at startup when
/// Jwt:SigningKey is missing or too short: Orders never mints tokens, but
/// it validates Identity's, so a bad key must stop the service while it is
/// still wiring up, not at the first authenticated request.
/// </summary>
public static class DependencyInjection
{
    public static IServiceCollection AddOrdersInfrastructure(this IServiceCollection services, IConfiguration config)
    {
        // Fail fast: a missing or too-short JWT signing key must stop the
        // service at startup, not at the first authenticated request.
        ValidateSigningKey(config["Jwt:SigningKey"]);

        // Database: the schema is managed by sql/09_orders.sql,
        // not by EF migrations.
        services.AddDbContext<OrdersDbContext>(options =>
            options.UseNpgsql(config.GetConnectionString("Orders")));

        // Application depends on the IOrdersDbContext / IUnitOfWork
        // abstractions; resolve them from the registered DbContext so all
        // three share one instance per scope.
        services.AddScoped<IOrdersDbContext>(sp =>
            sp.GetRequiredService<OrdersDbContext>());
        services.AddScoped<IUnitOfWork>(sp =>
            sp.GetRequiredService<OrdersDbContext>());

        services.AddScoped(typeof(IRepository<>), typeof(EfRepository<>));
        services.AddScoped<IChannelRepository, ChannelRepository>();
        services.AddScoped<IB2bCustomerRepository, B2bCustomerRepository>();
        services.AddScoped<IOrderRepository, OrderRepository>();
        services.AddScoped<IOrderLineRepository, OrderLineRepository>();
        services.AddScoped<ICreditCheckRepository, CreditCheckRepository>();
        services.AddScoped<IFulfilmentRepository, FulfilmentRepository>();
        services.AddScoped<IFulfilmentLineRepository, FulfilmentLineRepository>();
        services.AddScoped<IDeliveryRepository, DeliveryRepository>();
        services.AddScoped<IDeliverySlotRepository, DeliverySlotRepository>();
        services.AddScoped<IServiceableAreaRepository, ServiceableAreaRepository>();
        services.AddScoped<IDeliveryChargeRuleRepository, DeliveryChargeRuleRepository>();
        services.AddScoped<IOrderInvoiceRepository, OrderInvoiceRepository>();
        services.AddScoped<IOrderInvoiceLineRepository, OrderInvoiceLineRepository>();
        services.AddScoped<IDispatchDocumentRepository, DispatchDocumentRepository>();
        services.AddScoped<IDeliveryLineRepository, DeliveryLineRepository>();
        services.AddScoped<ICodCollectionRepository, CodCollectionRepository>();
        services.AddScoped<ICourierSettlementRepository, CourierSettlementRepository>();
        services.AddScoped<ICourierSettlementLineRepository, CourierSettlementLineRepository>();
        services.AddScoped<IPickupRequestRepository, PickupRequestRepository>();
        services.AddScoped<INotificationLogRepository, NotificationLogRepository>();
        services.AddScoped<IChannelOrderImportRepository, ChannelOrderImportRepository>();
        services.AddScoped<IOrderLineSubstitutionRepository, OrderLineSubstitutionRepository>();
        // Slice 9 placeholder seams: interface + config only, no live vendor.
        var deliveryOptions = new DeliveryOptions
        {
            NotificationProvider = config["Notifications:Provider"],
            LogisticsProvider = config["Logistics:Provider"],
            InterStateTax = bool.TryParse(config["Orders:InterStateTax"], out var inter) && inter,
            PlaceOfSupply = config["Orders:PlaceOfSupply"],
        };
        services.AddSingleton(deliveryOptions);
        services.AddScoped<INotificationGateway, PlaceholderNotificationGateway>();
        services.AddScoped<ICourierGateway, PlaceholderCourierGateway>();
        // C7 storefront checkout authority (Catalog/Pricing/Inventory/
        // Customer storefront reads over HTTP; base URLs from config,
        // localhost service ports by default).
        var checkoutOptions = new StorefrontCheckoutOptions
        {
            CatalogBaseUrl = config["StorefrontCheckout:CatalogBaseUrl"]
                ?? "http://localhost:5002",
            PricingBaseUrl = config["StorefrontCheckout:PricingBaseUrl"]
                ?? "http://localhost:5003",
            InventoryBaseUrl = config["StorefrontCheckout:InventoryBaseUrl"]
                ?? "http://localhost:5006",
            CustomerBaseUrl = config["StorefrontCheckout:CustomerBaseUrl"]
                ?? "http://localhost:5011",
            ChannelCode = config["StorefrontCheckout:ChannelCode"] ?? "STOREFRONT",
            ChannelName = config["StorefrontCheckout:ChannelName"] ?? "Storefront",
        };
        services.AddSingleton(checkoutOptions);
        services.AddHttpClient<IStorefrontCheckoutAuthority,
            HttpStorefrontCheckoutAuthority>(client =>
                client.Timeout = TimeSpan.FromSeconds(10));
        services.AddScoped<IInboxStore, EfInboxStore>();
        services.AddScoped<IOutboxWriter, OutboxWriter>();
        return services;
    }

    private static string ValidateSigningKey(string? key)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            throw new InvalidOperationException(
                "Jwt:SigningKey is not configured. Set it from environment/config — never commit a real key.");
        }

        if (key.Length < 32)
        {
            throw new InvalidOperationException(
                "Jwt:SigningKey must be at least 32 characters for HMAC-SHA256.");
        }

        return key;
    }
}
