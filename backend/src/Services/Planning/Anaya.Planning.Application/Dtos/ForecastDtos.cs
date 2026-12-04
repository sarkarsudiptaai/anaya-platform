using Anaya.Planning.Domain;

namespace Anaya.Planning.Application;

public sealed record CreateForecastRequest(Guid SkuId, Guid StoreId, string Period,
    decimal ForecastQty);

public sealed record UpdateForecastRequest(decimal ForecastQty);

public sealed record RecordActualQtyRequest(decimal? ActualQty);

public sealed record ForecastResponse(Guid Id, Guid SkuId, Guid StoreId, string Period,
    decimal ForecastQty, decimal? ActualQty,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, int Version)
{
    public static ForecastResponse From(Forecast e) => new(e.Id, e.SkuId, e.StoreId,
        e.Period, e.ForecastQty, e.ActualQty, e.CreatedAt, e.UpdatedAt, e.Version);
}
