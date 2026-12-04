using Anaya.Shared.Kernel;

namespace Anaya.Planning.Domain;

/// <summary>
/// Forecast and actual quantity for one SKU at one store for one period.
/// The DDL records the forecast — it does not state how a forecast is
/// computed, so no forecasting model is invented here: the caller states
/// the forecast quantity, and the actual quantity is recorded as the
/// period's sales become known. The forecast is a quantity, not money.
/// Once an evaluation exists for this forecast, it is a measured record
/// and is no longer edited — the guard lives in the handlers, which can
/// see the evaluations; this entity cannot.
/// </summary>
public sealed class Forecast : IAuditable
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid SkuId { get; private set; }
    public Guid StoreId { get; private set; }
    public string Period { get; private set; } = string.Empty;
    public decimal ForecastQty { get; private set; }
    public decimal? ActualQty { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // EF Core.
    private Forecast()
    {
    }

    private Forecast(Guid skuId, Guid storeId, string period, decimal forecastQty)
    {
        Id = Guid.NewGuid();
        SkuId = skuId;
        StoreId = storeId;
        Period = period;
        ForecastQty = forecastQty;
    }

    public static Result<Forecast> Create(Guid skuId, Guid storeId, string period,
        decimal forecastQty)
    {
        if (skuId == Guid.Empty)
        {
            return Result<Forecast>.Failure(Errors.Validation("SkuId is required."));
        }

        if (storeId == Guid.Empty)
        {
            return Result<Forecast>.Failure(Errors.Validation("StoreId is required."));
        }

        if (string.IsNullOrWhiteSpace(period))
        {
            return Result<Forecast>.Failure(Errors.Validation("Period is required."));
        }

        if (forecastQty < 0)
        {
            return Result<Forecast>.Failure(Errors.Validation(
                "ForecastQty cannot be negative."));
        }

        return Result<Forecast>.Success(
            new Forecast(skuId, storeId, period.Trim(), forecastQty));
    }

    /// <summary>Changes the forecast quantity. Callers must not call this once an evaluation exists.</summary>
    public Result UpdateForecastQty(decimal forecastQty)
    {
        if (forecastQty < 0)
        {
            return Result.Failure(Errors.Validation(
                "ForecastQty cannot be negative."));
        }

        ForecastQty = forecastQty;
        return Result.Success();
    }

    /// <summary>Records the actual quantity for the period (null clears it, back to unknown).</summary>
    public Result RecordActualQty(decimal? actualQty)
    {
        if (actualQty is < 0)
        {
            return Result.Failure(Errors.Validation(
                "ActualQty cannot be negative."));
        }

        ActualQty = actualQty;
        return Result.Success();
    }
}
