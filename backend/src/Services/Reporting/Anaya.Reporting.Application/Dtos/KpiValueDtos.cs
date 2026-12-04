using Anaya.Reporting.Domain;

namespace Anaya.Reporting.Application;

public sealed record KpiValueResponse(Guid Id, string KpiId, string Period,
    Guid? StoreId, Guid? CategoryId, Guid? SkuId, Guid? CashierId, Guid? SupplierId,
    string? Channel, IReadOnlyDictionary<string, decimal> Components, decimal? Value,
    string UpdateMode, string? LastEventId, DateTimeOffset UpdatedAt)
{
    public static KpiValueResponse From(KpiValue e) => new(e.Id, e.KpiId, e.Period,
        e.Dimensions.StoreId, e.Dimensions.CategoryId, e.Dimensions.SkuId,
        e.Dimensions.CashierId, e.Dimensions.SupplierId, e.Dimensions.Channel,
        e.Components, e.Value, e.UpdateMode, e.LastEventId, e.UpdatedAt);
}
