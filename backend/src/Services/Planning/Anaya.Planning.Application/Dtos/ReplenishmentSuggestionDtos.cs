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
