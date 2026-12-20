using Anaya.Planning.Domain;

namespace Anaya.Planning.Application;

public sealed record CreateReplenishmentSuggestionRequest(Guid SkuId, Guid StoreId,
    decimal SuggestedQty, string? Reason);

public sealed record ReplenishmentSuggestionResponse(Guid Id, Guid SkuId, Guid StoreId,
    decimal SuggestedQty, string? Reason, string Status, Guid? ApprovedBy,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, int Version)
{
    public static ReplenishmentSuggestionResponse From(ReplenishmentSuggestion e) => new(
        e.Id, e.SkuId, e.StoreId, e.SuggestedQty, e.Reason, e.Status, e.ApprovedBy,
        e.CreatedAt, e.UpdatedAt, e.Version);
}

public sealed record UpsertReplenishmentParameterRequest(Guid SkuId, Guid StoreId,
    decimal ReorderPointQty, decimal MinQty, decimal MaxQty, decimal SafetyStockQty,
    int LeadTimeDays, decimal PresentationQty, string SourceKind,
    Guid? SupplierId, Guid? FromStoreId, bool IsActive = true);
public sealed record ReplenishmentParameterResponse(Guid Id, Guid SkuId, Guid StoreId,
    decimal ReorderPointQty, decimal MinQty, decimal MaxQty, decimal SafetyStockQty,
    int LeadTimeDays, decimal PresentationQty, string SourceKind,
    Guid? SupplierId, Guid? FromStoreId, bool IsActive)
{
    public static ReplenishmentParameterResponse From(ReplenishmentParameter e) => new(e.Id,
        e.SkuId, e.StoreId, e.ReorderPointQty, e.MinQty, e.MaxQty, e.SafetyStockQty,
        e.LeadTimeDays, e.PresentationQty, e.SourceKind, e.SupplierId, e.FromStoreId, e.IsActive);
}
/// <summary>Stock snapshot supplied by caller (frontend reads Inventory ATP +
/// in-transit; Planning never reads Inventory's database).</summary>
public sealed record EvaluateReplenishmentSignalRequest(Guid SkuId, Guid StoreId,
    decimal AtpQty, decimal InTransitQty, decimal AvgDailyDemand);
public sealed record EvaluateReplenishmentSignalResponse(bool Triggered, decimal ProjectedQty,
    decimal TriggerQty, decimal SuggestedQty, string Reason,
    ReplenishmentSuggestionResponse? Suggestion, bool AlreadyPending);
public sealed record MarkOrderedRequest(Guid? LinkedDocumentId);
