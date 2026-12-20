using Anaya.Shared.Kernel;
namespace Anaya.Planning.Domain;
/// <summary>Slice 8 (S-E8.4): replenishment parameters per SKU×store.</summary>
public sealed class ReplenishmentParameter : IAuditable
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid SkuId { get; private set; }
    public Guid StoreId { get; private set; }
    public decimal ReorderPointQty { get; private set; }
    public decimal MinQty { get; private set; }
    public decimal MaxQty { get; private set; }
    public decimal SafetyStockQty { get; private set; }
    public int LeadTimeDays { get; private set; }
    public decimal PresentationQty { get; private set; }
    /// <summary>PO (supplier) or TRANSFER (from another store).</summary>
    public string SourceKind { get; private set; } = "PO";
    public Guid? SupplierId { get; private set; }
    public Guid? FromStoreId { get; private set; }
    public bool IsActive { get; private set; } = true;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }
    private ReplenishmentParameter() { }
    public static Result<ReplenishmentParameter> Create(Guid skuId, Guid storeId,
        decimal reorderPointQty, decimal minQty, decimal maxQty, decimal safetyStockQty,
        int leadTimeDays, decimal presentationQty, string sourceKind,
        Guid? supplierId, Guid? fromStoreId)
    {
        if (skuId == Guid.Empty || storeId == Guid.Empty)
            return Result<ReplenishmentParameter>.Failure(Errors.Validation("SkuId and StoreId are required."));
        if (reorderPointQty < 0 || minQty < 0 || safetyStockQty < 0 || presentationQty < 0)
            return Result<ReplenishmentParameter>.Failure(Errors.Validation("Quantities must not be negative."));
        if (maxQty <= 0 || maxQty < minQty)
            return Result<ReplenishmentParameter>.Failure(Errors.Validation("MaxQty must be positive and at least MinQty."));
        if (leadTimeDays < 0)
            return Result<ReplenishmentParameter>.Failure(Errors.Validation("LeadTimeDays must not be negative."));
        var kind = (sourceKind ?? "PO").Trim().ToUpperInvariant();
        if (kind is not ("PO" or "TRANSFER"))
            return Result<ReplenishmentParameter>.Failure(Errors.Validation("SourceKind must be PO or TRANSFER."));
        if (kind == "TRANSFER" && (!fromStoreId.HasValue || fromStoreId.Value == storeId))
            return Result<ReplenishmentParameter>.Failure(Errors.Validation("TRANSFER source needs a different FromStoreId."));
        return Result<ReplenishmentParameter>.Success(new ReplenishmentParameter
        {
            Id = Guid.NewGuid(), SkuId = skuId, StoreId = storeId,
            ReorderPointQty = reorderPointQty, MinQty = minQty, MaxQty = maxQty,
            SafetyStockQty = safetyStockQty, LeadTimeDays = leadTimeDays,
            PresentationQty = presentationQty, SourceKind = kind,
            SupplierId = supplierId, FromStoreId = fromStoreId,
        });
    }
    public Result Update(decimal reorderPointQty, decimal minQty, decimal maxQty,
        decimal safetyStockQty, int leadTimeDays, decimal presentationQty,
        string sourceKind, Guid? supplierId, Guid? fromStoreId, bool isActive)
    {
        var probe = Create(SkuId, StoreId, reorderPointQty, minQty, maxQty, safetyStockQty,
            leadTimeDays, presentationQty, sourceKind, supplierId, fromStoreId);
        if (probe.IsFailure) return Result.Failure(probe.Error!);
        var v = probe.Value!;
        ReorderPointQty = v.ReorderPointQty; MinQty = v.MinQty; MaxQty = v.MaxQty;
        SafetyStockQty = v.SafetyStockQty; LeadTimeDays = v.LeadTimeDays;
        PresentationQty = v.PresentationQty; SourceKind = v.SourceKind;
        SupplierId = v.SupplierId; FromStoreId = v.FromStoreId; IsActive = isActive;
        return Result.Success();
    }
}
/// <summary>S-E8.5 signal maths (deterministic, no ML): projected =
/// ATP + in-transit − lead-time demand; trigger at reorder point or safety
/// stock (whichever higher); order up to max, at least presentation qty,
/// rounded up to presentation multiple when set.</summary>
public static class ReplenishmentSignalEngine
{
    public sealed record Signal(bool Triggered, decimal ProjectedQty, decimal TriggerQty,
        decimal SuggestedQty, string Reason);
    public static Signal Evaluate(ReplenishmentParameter p, decimal atp, decimal inTransit,
        decimal avgDailyDemand)
    {
        var leadDemand = Math.Max(0, avgDailyDemand) * p.LeadTimeDays;
        var projected = atp + inTransit - leadDemand;
        var trigger = Math.Max(p.ReorderPointQty, p.SafetyStockQty);
        if (!p.IsActive || projected > trigger)
            return new Signal(false, projected, trigger, 0,
                $"Projected {projected} above trigger {trigger}; no replenishment.");
        var qty = Math.Max(p.MaxQty - projected, p.PresentationQty);
        qty = Math.Max(qty, p.MinQty - projected);
        if (p.PresentationQty > 0)
            qty = Math.Ceiling(qty / p.PresentationQty) * p.PresentationQty;
        return new Signal(true, projected, trigger, qty,
            $"ATP {atp} + in-transit {inTransit} - lead demand {leadDemand} = projected {projected} <= trigger {trigger} (ROP {p.ReorderPointQty}, safety {p.SafetyStockQty}); order up to max {p.MaxQty}.");
    }
}
