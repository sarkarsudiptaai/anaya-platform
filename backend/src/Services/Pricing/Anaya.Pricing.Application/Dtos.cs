using Anaya.Pricing.Application.Cqrs;
using Anaya.Pricing.Domain;
using Anaya.Shared.Kernel;

namespace Anaya.Pricing.Application;

// ---------- Responses ----------

public sealed record PriceListResponse(Guid Id, string Code, string Name, string Scope,
    Guid? StoreId, string Currency, string Status, DateOnly? EffectiveFrom, DateOnly? EffectiveTo,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, int Version)
{
    public static PriceListResponse From(PriceList p) => new(p.Id, p.Code, p.Name, p.Scope,
        p.StoreId, p.Currency, p.Status, p.EffectiveFrom, p.EffectiveTo,
        p.CreatedAt, p.UpdatedAt, p.Version);
}

public sealed record PriceListItemResponse(Guid Id, Guid PriceListId, Guid SkuId,
    decimal? Mrp, decimal? SellingPrice, DateOnly ValidFrom, DateOnly? ValidTo,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, int Version)
{
    public static PriceListItemResponse From(PriceListItem i) => new(i.Id, i.PriceListId, i.SkuId,
        i.Mrp, i.SellingPrice, i.ValidFrom, i.ValidTo, i.CreatedAt, i.UpdatedAt, i.Version);
}

public sealed record DiscountRuleResponse(Guid Id, string Code, string Name, string DiscountType,
    decimal Value, decimal? MaxDiscountAmount, DateOnly? ValidFrom, DateOnly? ValidTo, string Status,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, int Version)
{
    public static DiscountRuleResponse From(DiscountRule r) => new(r.Id, r.Code, r.Name, r.DiscountType,
        r.Value, r.MaxDiscountAmount, r.ValidFrom, r.ValidTo, r.Status,
        r.CreatedAt, r.UpdatedAt, r.Version);
}

public sealed record PromotionResponse(Guid Id, string Code, string Name, string? PromotionType,
    DateTimeOffset? StartsAt, DateTimeOffset? EndsAt, string Status,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, int Version)
{
    public static PromotionResponse From(Promotion p) => new(p.Id, p.Code, p.Name, p.PromotionType,
        p.StartsAt, p.EndsAt, p.Status, p.CreatedAt, p.UpdatedAt, p.Version);
}

public sealed record PromotionSkuResponse(Guid Id, Guid PromotionId, Guid SkuId,
    string DiscountType, decimal Value, DateTimeOffset CreatedAt)
{
    public static PromotionSkuResponse From(PromotionSku s) => new(s.Id, s.PromotionId, s.SkuId,
        s.DiscountType, s.Value, s.CreatedAt);
}

public sealed record PriceChangeRequestResponse(Guid Id, Guid SkuId, decimal? OldPrice,
    decimal NewPrice, string? Reason, Guid? RequestedBy, string Status, Guid? ApprovedBy,
    bool? MarginCheckPassed, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, int Version)
{
    public static PriceChangeRequestResponse From(PriceChangeRequest r) => new(r.Id, r.SkuId,
        r.OldPrice, r.NewPrice, r.Reason, r.RequestedBy, r.Status, r.ApprovedBy,
        r.MarginCheckPassed, r.CreatedAt, r.UpdatedAt, r.Version);
}

public sealed record PriceHistoryResponse(Guid Id, Guid SkuId, Guid? PriceListId,
    decimal? OldPrice, decimal? NewPrice, Guid? ChangedBy, string? Reason, DateTimeOffset CreatedAt)
{
    public static PriceHistoryResponse From(PriceHistory h) => new(h.Id, h.SkuId, h.PriceListId,
        h.OldPrice, h.NewPrice, h.ChangedBy, h.Reason, h.CreatedAt);
}

/// <summary>The price a till or an order should charge right now.</summary>
public sealed record EffectivePriceResponse(Guid SkuId, Guid? PriceListId, string? PriceListCode,
    decimal? Mrp, decimal SellingPrice, decimal DiscountAmount, decimal FinalPrice,
    string? AppliedPromotionCode, DateOnly AsOf);

// ---------- Commands (writes) ----------
// User ids (ChangedBy / RequestedBy / ApproverId) are set by the controller
// from the "sub" claim of the Identity-minted JWT — handlers never read
// HttpContext, and there is no ICurrentUser abstraction to swap.

public sealed record CreatePriceListCommand(string Code, string Name, string Scope,
    Guid? StoreId, string? Currency, DateOnly? EffectiveFrom, DateOnly? EffectiveTo)
    : ICommand<PriceListResponse>;

public sealed record ActivatePriceListCommand(Guid PriceListId) : ICommand<PriceListResponse>;

public sealed record ArchivePriceListCommand(Guid PriceListId) : ICommand<PriceListResponse>;

/// <summary>Set (or replace) the price of one SKU in one price list. Direct set — use the approval flow for margin-sensitive changes.</summary>
public sealed record SetPriceCommand(Guid PriceListId, Guid SkuId, decimal? Mrp,
    decimal SellingPrice, DateOnly ValidFrom, DateOnly? ValidTo, string? Reason, Guid? ChangedBy)
    : ICommand<PriceListItemResponse>;

public sealed record CreateDiscountRuleCommand(string Code, string Name, string DiscountType,
    decimal Value, decimal? MaxDiscountAmount, DateOnly? ValidFrom, DateOnly? ValidTo)
    : ICommand<DiscountRuleResponse>;

public sealed record ActivateDiscountRuleCommand(Guid DiscountRuleId) : ICommand<DiscountRuleResponse>;

public sealed record CreatePromotionCommand(string Code, string Name, string? PromotionType,
    DateTimeOffset? StartsAt, DateTimeOffset? EndsAt,
    decimal? PercentOff = null, decimal? ThresholdAmount = null, decimal? AmountOff = null,
    decimal? BuyQty = null, decimal? GetQty = null, Guid? RuleSkuId = null, bool Stackable = false)
    : ICommand<PromotionResponse>;

public sealed record ActivatePromotionCommand(Guid PromotionId) : ICommand<PromotionResponse>;

public sealed record EndPromotionCommand(Guid PromotionId) : ICommand<PromotionResponse>;

public sealed record CancelPromotionCommand(Guid PromotionId) : ICommand<PromotionResponse>;

public sealed record AddPromotionSkuCommand(Guid PromotionId, Guid SkuId,
    string DiscountType, decimal Value) : ICommand<PromotionSkuResponse>;

public sealed record RequestPriceChangeCommand(Guid SkuId, decimal NewPrice,
    string? Reason, bool? MarginCheckPassed, Guid? RequestedBy)
    : ICommand<PriceChangeRequestResponse>;

public sealed record ApprovePriceChangeCommand(Guid RequestId, bool? MarginCheckPassed, Guid ApproverId)
    : ICommand<PriceChangeRequestResponse>;

public sealed record RejectPriceChangeCommand(Guid RequestId) : ICommand<PriceChangeRequestResponse>;

public sealed record ApplyPriceChangeCommand(Guid RequestId, Guid PriceListId, Guid? ChangedBy)
    : ICommand<PriceChangeRequestResponse>;

// ---------- Queries (reads) ----------

public sealed record ListPriceListsQuery(PaginationParams Pagination) : IQuery<PagedResult<PriceListResponse>>;
public sealed record GetPriceListQuery(Guid PriceListId) : IQuery<PriceListResponse>;
public sealed record ListPriceListItemsQuery(Guid PriceListId, PaginationParams Pagination) : IQuery<PagedResult<PriceListItemResponse>>;
public sealed record GetEffectivePriceQuery(Guid SkuId, Guid? StoreId, DateOnly? AsOf) : IQuery<EffectivePriceResponse>;
public sealed record ListDiscountRulesQuery(PaginationParams Pagination) : IQuery<PagedResult<DiscountRuleResponse>>;
public sealed record ListPromotionsQuery(PaginationParams Pagination) : IQuery<PagedResult<PromotionResponse>>;
public sealed record ListPromotionSkusQuery(Guid PromotionId, PaginationParams Pagination) : IQuery<PagedResult<PromotionSkuResponse>>;
public sealed record ListPriceHistoryQuery(Guid SkuId, PaginationParams Pagination) : IQuery<PagedResult<PriceHistoryResponse>>;
public sealed record GetPriceChangeRequestQuery(Guid RequestId) : IQuery<PriceChangeRequestResponse>;
public sealed record ListPendingPriceChangesQuery(PaginationParams Pagination) : IQuery<PagedResult<PriceChangeRequestResponse>>;
