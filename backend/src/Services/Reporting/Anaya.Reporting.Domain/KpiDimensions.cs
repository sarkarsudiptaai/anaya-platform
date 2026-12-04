namespace Anaya.Reporting.Domain;

/// <summary>
/// The dimensions a KPI value or report snapshot is cut by. Only the
/// dimensions D8 names for that KPI are ever set (see
/// REPORTING_DESIGN_SPEC.md §2) — a consumer never invents a dimension the
/// event does not carry. All fields are optional; a value row with no
/// dimensions is the tenant-wide figure for that period.
/// </summary>
public sealed record KpiDimensions(
    Guid? StoreId,
    Guid? CategoryId,
    Guid? SkuId,
    Guid? CashierId,
    Guid? SupplierId,
    string? Channel)
{
    public static KpiDimensions Empty => new(null, null, null, null, null, null);

    public static KpiDimensions ForStore(Guid storeId) =>
        new(storeId, null, null, null, null, null);

    public static KpiDimensions ForSkuInStore(Guid skuId, Guid storeId) =>
        new(storeId, null, skuId, null, null, null);

    public static KpiDimensions ForSupplier(Guid supplierId) =>
        new(null, null, null, null, supplierId, null);

    /// <summary>
    /// True when the two dimension sets do not contradict each other: for
    /// every dimension present in both, the values are equal. Used to decide
    /// whether a report snapshot is affected by a KPI value change (the
    /// staleness rule) — a snapshot cut by store X is stale when a value for
    /// store X changes, and a tenant-wide snapshot is stale when any value
    /// for its KPIs changes.
    /// </summary>
    public bool Overlaps(KpiDimensions other) =>
        (StoreId is null || other.StoreId is null || StoreId == other.StoreId)
        && (CategoryId is null || other.CategoryId is null || CategoryId == other.CategoryId)
        && (SkuId is null || other.SkuId is null || SkuId == other.SkuId)
        && (CashierId is null || other.CashierId is null || CashierId == other.CashierId)
        && (SupplierId is null || other.SupplierId is null || SupplierId == other.SupplierId)
        && (Channel is null || other.Channel is null || Channel == other.Channel);
}
