using System.Globalization;
using Anaya.Customer.Application;
using Anaya.Customer.Application.Repositories;
using Anaya.Customer.Infrastructure.Repositories;
using Anaya.Shared.Kernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Anaya.Customer.Infrastructure;

/// <summary>
/// Infrastructure registrations: the DbContext (schema managed by
/// sql/11_customer.sql, never by EF migrations), the repository implementations,
/// the unit of work (the DbContext itself, resolved scoped-from-concrete — the
/// same trick Production uses for <c>IProductionDbContext</c>), the idempotent
/// inbox store, and the outbox writer. Fails fast at startup when
/// Jwt:SigningKey is missing or too short: Customer never mints tokens, but
/// it validates Identity's, so a bad key must stop the service while it is
/// still wiring up, not at the first authenticated request.
/// </summary>
public static class DependencyInjection
{
    public static IServiceCollection AddCustomerInfrastructure(this IServiceCollection services, IConfiguration config)
    {
        // Fail fast: a missing or too-short JWT signing key must stop the
        // service at startup, not at the first authenticated request.
        ValidateSigningKey(config["Jwt:SigningKey"]);

        // Database: the schema is managed by sql/11_customer.sql,
        // not by EF migrations.
        services.AddDbContext<CustomerDbContext>(options =>
            options.UseNpgsql(config.GetConnectionString("Customer")));

        // Application depends on the ICustomerDbContext / IUnitOfWork
        // abstractions; resolve them from the registered DbContext so all
        // three share one instance per scope.
        services.AddScoped<ICustomerDbContext>(sp =>
            sp.GetRequiredService<CustomerDbContext>());
        services.AddScoped<IUnitOfWork>(sp =>
            sp.GetRequiredService<CustomerDbContext>());

        services.AddScoped(typeof(IRepository<>), typeof(EfRepository<>));
        services.AddScoped<ICustomerRepository, CustomerRepository>();
        services.AddScoped<ILoyaltyAccountRepository, LoyaltyAccountRepository>();
        services.AddScoped<ILoyaltyTransactionRepository, LoyaltyTransactionRepository>();
        services.AddScoped<ILoyaltyTierRepository, LoyaltyTierRepository>();
        services.AddScoped<ICustomerAddressRepository, CustomerAddressRepository>();
        services.AddScoped<IInboxStore, EfInboxStore>();
        services.AddScoped<IOutboxWriter, OutboxWriter>();

        // Slice 10 Part A repositories.
        services.AddScoped<ILoyaltyPointsLotRepository, LoyaltyPointsLotRepository>();
        services.AddScoped<ICustomerSegmentRepository, CustomerSegmentRepository>();
        services.AddScoped<ICampaignRepository, CampaignRepository>();
        services.AddScoped<ICouponRepository, CouponRepository>();
        services.AddScoped<ICustomerCreditAccountRepository, CustomerCreditAccountRepository>();
        services.AddScoped<ICustomerCreditTransactionRepository, CustomerCreditTransactionRepository>();
        services.AddScoped<ICustomerAuditLogRepository, CustomerAuditLogRepository>();

        // Slice 10 Part A options, bound from config (overrides the
        // Application defaults; last registration wins).
        services.AddSingleton(BindIdentityOptions(config));
        services.AddSingleton(BindLoyaltyOptions(config));
        // C6/G3-G4 storefront options. Deliberately NOT fail-fast: a missing
        // StorefrontJwt key only disables the storefront surface (503
        // NOT_CONFIGURED), it must not stop the running Customer service.
        services.AddSingleton(new StorefrontOptions
        {
            SigningKey = config["StorefrontJwt:SigningKey"],
            AllowDevCode = bool.TryParse(config["StorefrontOtp:AllowDevCode"], out var allowDev)
                && allowDev,
            SmsProvider = config["StorefrontOtp:SmsProvider"],
        });
        return services;
    }

    private static CustomerIdentityOptions BindIdentityOptions(IConfiguration config)
    {
        var options = new CustomerIdentityOptions();
        if (!string.IsNullOrWhiteSpace(config["CustomerIdentity:DefaultCountryCode"]))
        {
            options.DefaultCountryCode = config["CustomerIdentity:DefaultCountryCode"]!;
        }

        if (int.TryParse(config["CustomerIdentity:NationalNumberLength"],
                out var length) && length > 0)
        {
            options.NationalNumberLength = length;
        }

        return options;
    }

    private static LoyaltyOptions BindLoyaltyOptions(IConfiguration config)
    {
        var options = new LoyaltyOptions();
        if (bool.TryParse(config["Loyalty:EarnEnabled"], out var earnEnabled))
        {
            options.EarnEnabled = earnEnabled;
        }

        if (decimal.TryParse(config["Loyalty:EarnPointsPerRupee"],
                NumberStyles.Number, CultureInfo.InvariantCulture, out var perRupee)
            && perRupee >= 0)
        {
            options.EarnPointsPerRupee = perRupee;
        }

        if (bool.TryParse(config["Loyalty:EarnOnTaxInclusiveTotal"], out var taxInclusive))
        {
            options.EarnOnTaxInclusiveTotal = taxInclusive;
        }

        if (decimal.TryParse(config["Loyalty:MinimumBillAmount"],
                NumberStyles.Number, CultureInfo.InvariantCulture, out var minBill))
        {
            options.MinimumBillAmount = minBill;
        }

        if (int.TryParse(config["Loyalty:MaxPointsPerSale"], out var maxPoints))
        {
            options.MaxPointsPerSale = maxPoints;
        }

        options.ExcludedStoreIds = ParseGuidList(config, "Loyalty:ExcludedStoreIds");
        options.ExcludedSkuIds = ParseGuidList(config, "Loyalty:ExcludedSkuIds");

        if (int.TryParse(config["Loyalty:PointsExpiryMonths"], out var expiryMonths)
            && expiryMonths > 0)
        {
            options.PointsExpiryMonths = expiryMonths;
        }

        if (decimal.TryParse(config["Loyalty:PointValueRupees"],
                NumberStyles.Number, CultureInfo.InvariantCulture, out var pointValue)
            && pointValue >= 0)
        {
            options.PointValueRupees = pointValue;
        }

        if (int.TryParse(config["Loyalty:ExpirySweepIntervalHours"], out var sweepHours)
            && sweepHours > 0)
        {
            options.ExpirySweepIntervalHours = sweepHours;
        }

        if (int.TryParse(config["Loyalty:CreditDueDays"], out var dueDays) && dueDays > 0)
        {
            options.CreditDueDays = dueDays;
        }

        return options;
    }

    private static List<Guid> ParseGuidList(IConfiguration config, string section)
    {
        return config.GetSection(section).GetChildren()
            .Select(c => Guid.TryParse(c.Value, out var id) ? id : Guid.Empty)
            .Where(id => id != Guid.Empty)
            .ToList();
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
