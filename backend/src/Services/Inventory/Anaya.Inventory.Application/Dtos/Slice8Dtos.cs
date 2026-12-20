using Anaya.Inventory.Domain;
namespace Anaya.Inventory.Application;
public sealed record BatchBalanceResponse(Guid Id, Guid SkuId, Guid StoreId, Guid BatchId,
    string? BatchCode, DateOnly? ExpiryDate, string? BatchStatus,
    decimal Qty, decimal QuarantinedQty, decimal AvailableQty)
{
    public static BatchBalanceResponse From(BatchBalance e, Batch? b = null) => new(e.Id,
        e.SkuId, e.StoreId, e.BatchId, b?.BatchCode, b?.ExpiryDate, b?.Status,
        e.Qty, e.QuarantinedQty, e.AvailableQty);
}
public sealed record FefoPickResponse(Guid SkuId, Guid StoreId, decimal RequestedQty,
    decimal PickableQty, decimal ShortQty, IReadOnlyList<FefoPickLine> Lines);
public sealed record FefoPickLine(Guid BatchId, string BatchCode, DateOnly? ExpiryDate, decimal Qty);
public sealed record RecallTraceResponse(Guid BatchId, string BatchCode, string Status,
    IReadOnlyList<RecallTraceLine> Movements, IReadOnlyList<BatchBalanceResponse> Balances);
public sealed record RecallTraceLine(Guid LedgerId, Guid StoreId, string DocumentType,
    Guid DocumentId, string? DocumentNumber, string MovementType, decimal Qty, DateTimeOffset CreatedAt);
public sealed record InTransitResponse(Guid SkuId, Guid StoreId, decimal InTransitQty,
    decimal PhysicalQty, decimal AvailableQty);
public sealed record ValuationResponse(Guid Id, Guid SkuId, Guid StoreId, decimal QtyOnHand,
    decimal WeightedAverageCost, decimal TotalValue, DateTimeOffset UpdatedAt)
{
    public static ValuationResponse From(StockValuation e) => new(e.Id, e.SkuId, e.StoreId,
        e.QtyOnHand, e.WeightedAverageCost, e.TotalValue, e.UpdatedAt);
}
public sealed record ValuationSnapshotResponse(DateTimeOffset AsOf, int SkuStoreCount,
    decimal TotalQty, decimal TotalValue, IReadOnlyList<ValuationResponse> Lines);
public sealed record CogsSnapshotResponse(Guid Id, Guid SkuId, Guid StoreId, string DocumentType,
    Guid DocumentId, decimal Qty, decimal UnitCost, decimal Amount, bool CostKnown, DateTimeOffset CreatedAt)
{
    public static CogsSnapshotResponse From(CogsSnapshot e) => new(e.Id, e.SkuId, e.StoreId,
        e.DocumentType, e.DocumentId, e.Qty, e.UnitCost, e.Amount, e.CostKnown, e.CreatedAt);
}
public sealed record CreateAllocationPolicyRequest(string Channel, Guid? StoreId,
    int ChannelPriority, decimal SafetyStockQty, bool AllowOverAllocation);
public sealed record AllocationPolicyResponse(Guid Id, string Channel, Guid? StoreId,
    int ChannelPriority, decimal SafetyStockQty, bool AllowOverAllocation)
{
    public static AllocationPolicyResponse From(AllocationPolicy e) => new(e.Id, e.Channel,
        e.StoreId, e.ChannelPriority, e.SafetyStockQty, e.AllowOverAllocation);
}
public sealed record EvaluateAllocationRequest(Guid SkuId, Guid StoreId,
    IReadOnlyList<EvaluateAllocationDemand> Demands);
public sealed record EvaluateAllocationDemand(string Channel, decimal Qty);
public sealed record EvaluateAllocationResponse(Guid SkuId, Guid StoreId, decimal Atp,
    IReadOnlyList<AllocationPolicyEngine.Grant> Grants);
public sealed record ConfirmAllocationReceiptRequest(decimal QtyReceived);
public sealed record PartialReleaseReservationRequest(decimal Qty);
public sealed record RecountCycleCountLineRequest(decimal CountedQty);
