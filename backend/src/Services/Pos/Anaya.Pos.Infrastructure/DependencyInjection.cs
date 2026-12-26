using Anaya.Pos.Application;
using Anaya.Pos.Application.Repositories;
using Anaya.Pos.Infrastructure.Repositories;
using Anaya.Shared.Kernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Anaya.Pos.Infrastructure;

/// <summary>
/// Infrastructure registrations: the DbContext (schema managed by
/// sql/08_pos.sql, never by EF migrations), the repository implementations,
/// the unit of work (the DbContext itself, resolved scoped-from-concrete — the
/// same trick Production uses for <c>IProductionDbContext</c>), the idempotent
/// inbox store, and the outbox writer. Fails fast at startup when
/// Jwt:SigningKey is missing or too short: POS never mints tokens, but
/// it validates Identity's, so a bad key must stop the service while it is
/// still wiring up, not at the first authenticated request.
/// </summary>
public static class DependencyInjection
{
    public static IServiceCollection AddPosInfrastructure(this IServiceCollection services, IConfiguration config)
    {
        // Fail fast: a missing or too-short JWT signing key must stop the
        // service at startup, not at the first authenticated request.
        ValidateSigningKey(config["Jwt:SigningKey"]);

        // Database: the schema is managed by sql/08_pos.sql,
        // not by EF migrations.
        services.AddDbContext<PosDbContext>(options =>
            options.UseNpgsql(config.GetConnectionString("Pos")));

        // Application depends on the IPosDbContext / IUnitOfWork
        // abstractions; resolve them from the registered DbContext so all
        // three share one instance per scope.
        services.AddScoped<IPosDbContext>(sp =>
            sp.GetRequiredService<PosDbContext>());
        services.AddScoped<IUnitOfWork>(sp =>
            sp.GetRequiredService<PosDbContext>());

        services.AddScoped(typeof(IRepository<>), typeof(EfRepository<>));
        services.AddScoped<IDaySessionRepository, DaySessionRepository>();
        services.AddScoped<ISaleRepository, SaleRepository>();
        services.AddScoped<ISaleLineRepository, SaleLineRepository>();
        services.AddScoped<ISalePaymentRepository, SalePaymentRepository>();
        services.AddScoped<IVoidRepository, VoidRepository>();
        services.AddScoped<IOfflineSyncQueueRepository, OfflineSyncQueueRepository>();
        services.AddScoped<ISyncConflictRepository, SyncConflictRepository>();
        services.AddScoped<IPosAuditLogRepository, PosAuditLogRepository>();
        services.AddScoped<IDeviceRepository, DeviceRepository>();
        services.AddScoped<IStoreAssortmentRepository, StoreAssortmentRepository>();
        services.AddScoped<IStorePriceListAssignmentRepository, StorePriceListAssignmentRepository>();
        services.AddScoped<IMasterPackRepository, MasterPackRepository>();
        services.AddScoped<IOfflineIngestionRepository, OfflineIngestionRepository>();
        services.AddScoped<IHandheldTaskRepository, HandheldTaskRepository>();
        services.AddScoped<ILabelPrintJobRepository, LabelPrintJobRepository>();
        services.AddScoped<IShiftSessionRepository, ShiftSessionRepository>();
        services.AddScoped<ICashMovementRepository, CashMovementRepository>();
        services.AddScoped<IDayCloseReportRepository, DayCloseReportRepository>();
        services.AddScoped<IInvoiceSeriesRepository, InvoiceSeriesRepository>();
        services.AddScoped<ISaleLineVoidRepository, SaleLineVoidRepository>();
        // Slice 6 money authority policy (config Pos:*).
        services.AddSingleton(new MoneyAuthorityOptions(
            !bool.TryParse(config["Pos:PriceIncludesTax"], out var pit) || pit,
            decimal.TryParse(config["Pos:CashierDiscountCapPercent"], out var cap) ? cap : 10m,
            decimal.TryParse(config["Pos:PayoutApprovalThreshold"], out var pat) ? pat : 5000m,
            decimal.TryParse(config["Pos:VarianceApprovalThreshold"], out var vat) ? vat : 100m,
            double.TryParse(config["Pos:HoldExpiryHours"], out var heh) ? heh : 4,
            decimal.TryParse(config["Pos:DrawerLimit"], out var dl) ? dl : 50000m,
            config["Pos:StoreStateCode"],
            config["Pos:InvoiceSeriesCode"] ?? "INV"));
        services.AddSingleton(new OfflinePolicyOptions(
            decimal.TryParse(config["Pos:OfflineMaxSaleValue"], out var msv) ? msv : 100000m,
            decimal.TryParse(config["Pos:OfflineMaxQueuedValue"], out var mqv) ? mqv : 500000m,
            int.TryParse(config["Pos:OfflineMaxQueuedCount"], out var mqc) ? mqc : 500,
            double.TryParse(config["Pos:OfflinePackWarnAgeHours"], out var pw) ? pw : 24,
            double.TryParse(config["Pos:OfflinePackBlockAgeHours"], out var pb) ? pb : 168,
            decimal.TryParse(config["Pos:OfflineReturnCap"], out var rc) ? rc : 5000m,
            double.TryParse(config["Pos:OfflineLateAcceptHours"], out var la) ? la : 72,
            double.TryParse(config["Pos:OfflineClockSkewMinutes"], out var cs) ? cs : 15,
            config["Pos:MinimumClientVersion"]));
        services.AddSingleton(new DeviceSyncOptions(
            double.TryParse(config["Pos:EnrolmentHours"], out var eh) ? eh : 72,
            double.TryParse(config["Pos:SyncStaleHours"], out var sh) ? sh : 24,
            double.TryParse(config["Pos:DeviceOnlineMinutes"], out var om) ? om : 5));
        services.AddScoped<IInboxStore, EfInboxStore>();
        services.AddSingleton(new BusinessDayOptions(
            config["Pos:BusinessTimeZone"] ?? "Asia/Kolkata",
            config["Pos:BusinessDayCutoff"] ?? "00:00"));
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
