using System.Text.Json;
using Anaya.Pos.Application.Repositories;
using Anaya.Pos.Domain;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;

namespace Anaya.Pos.Application.Consumers;

/// <summary>
/// Master propagation into the POS pack (S-E3.5): Catalog SKU/category/UoM/
/// tax and Pricing price/promotion events upsert the pack projection and
/// Slice 10 Part B: Customer events maintain the privacy-scoped CUSTOMER
/// pack scope (phone/name/tier/points/udhaar/consent only) so an offline
/// till can attach a known customer and bound redeem/credit against the
/// last-synced balance (labelled stale by pack version on device).
/// Merge = forced tombstone with survivor pointer; erase = forced
/// DELETE tombstone. Partial balance events merge into the stored
/// snapshot; stale events (older than the snapshot) never regress it.
/// append to the versioned change feed, so every enrolled device delta-syncs
/// the change and acks it (S-E3.2). Deactivation is a cascade: the SKU pack
/// row becomes a non-sellable tombstone (forced), so no stale sellable copy
/// survives on a till. Idempotent via inbox_events (event name + entity +
/// occurred-at); redelivery is a no-op. Search-index and reporting
/// consumers are separate stories — no search index exists yet, and
/// Reporting keeps its own consumers; the pack is the till's truth.
/// Cache: Catalog clears its SKU read-through cache (Redis when configured)
/// on update/deactivate at the source; POS holds no second SKU cache.
/// </summary>
public sealed class MasterPropagationHandler
{
    private readonly IInboxStore _inbox;
    private readonly IMasterPackRepository _pack;
    private readonly IUnitOfWork _uow;

    public MasterPropagationHandler(IInboxStore inbox, IMasterPackRepository pack,
        IUnitOfWork uow)
    {
        _inbox = inbox; _pack = pack; _uow = uow;
    }

    private MasterPackWriter Writer => new(_pack);

    private async Task<Result> OnceAsync(string eventId, Guid tenantId,
        Func<Task> apply, CancellationToken ct)
    {
        if (!await _inbox.TryRecordAsync(eventId, tenantId, ct))
            return Result.Success(); // redelivery
        await apply();
        await _uow.SaveChangesAsync(ct);
        return Result.Success();
    }

    public Task<Result> HandleAsync(CatalogSkuCreated evt, CancellationToken ct = default) =>
        OnceAsync($"CatalogSkuCreated:{evt.SkuId}:{evt.OccurredAt:O}", evt.TenantId,
            () => ApplySkuAsync(evt.SkuId, evt.SkuCode, evt.Name, evt.CategoryId, evt.BrandId,
                evt.BaseUomId, evt.HsnCode, evt.Barcode, evt.PluCode, evt.IsActive, ct), ct);

    public Task<Result> HandleAsync(CatalogSkuUpdated evt, CancellationToken ct = default) =>
        OnceAsync($"CatalogSkuUpdated:{evt.SkuId}:{evt.OccurredAt:O}", evt.TenantId,
            () => ApplySkuAsync(evt.SkuId, evt.SkuCode, evt.Name, evt.CategoryId, evt.BrandId,
                evt.BaseUomId, evt.HsnCode, evt.Barcode, evt.PluCode, evt.IsActive, ct), ct);

    private async Task ApplySkuAsync(Guid skuId, string skuCode, string? name,
        Guid? categoryId, Guid? brandId, Guid? baseUomId, string? hsnCode,
        string? barcode, string? pluCode, bool isActive, CancellationToken ct)
    {
        var payload = JsonSerializer.Serialize(new
        {
            skuId, skuCode, name, categoryId, brandId, baseUomId, hsnCode, barcode,
            pluCode, isActive,
        });
        await Writer.ApplyAsync("ALL", MasterPackItem.Sku, skuId, skuId,
            isActive ? MasterChange.Upsert : MasterChange.Block, payload,
            isActive, !isActive, null, ct);
    }

    public Task<Result> HandleAsync(CatalogCategoryCreated evt, CancellationToken ct = default) =>
        OnceAsync($"CatalogCategoryCreated:{evt.CategoryId}:{evt.OccurredAt:O}", evt.TenantId,
            () => ApplyCategoryAsync(evt.CategoryId, evt.Code, evt.Name, ct), ct);

    public Task<Result> HandleAsync(CatalogCategoryUpdated evt, CancellationToken ct = default) =>
        OnceAsync($"CatalogCategoryUpdated:{evt.CategoryId}:{evt.OccurredAt:O}", evt.TenantId,
            () => ApplyCategoryAsync(evt.CategoryId, evt.Code, evt.Name, ct), ct);

    private async Task ApplyCategoryAsync(Guid id, string code, string name,
        CancellationToken ct) =>
        await Writer.ApplyAsync("ALL", MasterPackItem.Category, id, null,
            MasterChange.Upsert,
            JsonSerializer.Serialize(new { categoryId = id, code, name }),
            true, false, null, ct);

    public Task<Result> HandleAsync(CatalogUomCreated evt, CancellationToken ct = default) =>
        OnceAsync($"CatalogUomCreated:{evt.UomId}:{evt.OccurredAt:O}", evt.TenantId,
            () => ApplyUomAsync(evt.UomId, evt.Code, evt.Name, ct), ct);

    public Task<Result> HandleAsync(CatalogUomUpdated evt, CancellationToken ct = default) =>
        OnceAsync($"CatalogUomUpdated:{evt.UomId}:{evt.OccurredAt:O}", evt.TenantId,
            () => ApplyUomAsync(evt.UomId, evt.Code, evt.Name, ct), ct);

    private async Task ApplyUomAsync(Guid id, string code, string? name, CancellationToken ct) =>
        await Writer.ApplyAsync("ALL", MasterPackItem.Uom, id, null, MasterChange.Upsert,
            JsonSerializer.Serialize(new { uomId = id, code, name }), true, false, null, ct);

    public Task<Result> HandleAsync(CatalogTaxSlabCreated evt, CancellationToken ct = default) =>
        OnceAsync($"CatalogTaxSlabCreated:{evt.TaxSlabId}:{evt.OccurredAt:O}", evt.TenantId,
            async () =>
            {
                var payload = JsonSerializer.Serialize(new
                {
                    taxSlabId = evt.TaxSlabId, code = evt.Code, cgstRate = evt.CgstRate,
                    sgstRate = evt.SgstRate, igstRate = evt.IgstRate,
                    effectiveFrom = evt.EffectiveFrom, effectiveTo = evt.EffectiveTo,
                });
                await Writer.ApplyAsync("ALL", MasterPackItem.TaxSlab, evt.TaxSlabId, null,
                    MasterChange.Upsert, payload, true, false,
                    evt.EffectiveFrom is { } d
                        ? new DateTimeOffset(d.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero)
                        : null, ct);
            }, ct);

    public Task<Result> HandleAsync(CatalogHsnMasterCreated evt, CancellationToken ct = default) =>
        OnceAsync($"CatalogHsnMasterCreated:{evt.HsnMasterId}:{evt.OccurredAt:O}",
            evt.TenantId, async () =>
            {
                var payload = JsonSerializer.Serialize(new
                {
                    hsnMasterId = evt.HsnMasterId, hsnCode = evt.HsnCode,
                    description = evt.Description, gstRate = evt.GstRate,
                });
                await Writer.ApplyAsync("ALL", MasterPackItem.Hsn, evt.HsnMasterId,
                    null, MasterChange.Upsert, payload, true, false, null, ct);
            }, ct);

    public Task<Result> HandleAsync(PricingPriceChanged evt, CancellationToken ct = default) =>
        OnceAsync($"PricingPriceChanged:{evt.PriceListId}:{evt.SkuId}:{evt.OccurredAt:O}",
            evt.TenantId, async () =>
            {
                // Price entity id is the SKU within its price-list scope:
                // one current price per SKU per list in the pack.
                var payload = JsonSerializer.Serialize(new
                {
                    skuId = evt.SkuId, priceListId = evt.PriceListId, mrp = evt.Mrp,
                    sellingPrice = evt.NewPrice, validFrom = evt.ValidFrom,
                    validTo = evt.ValidTo,
                });
                await Writer.ApplyAsync(MasterPackItem.PriceListScope(evt.PriceListId),
                    MasterPackItem.Price, evt.SkuId, evt.SkuId, MasterChange.Upsert,
                    payload, true, false,
                    evt.ValidFrom is { } d
                        ? new DateTimeOffset(d.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero)
                        : null, ct);
            }, ct);

    public Task<Result> HandleAsync(PricingPromotionCreated evt,
        CancellationToken ct = default) =>
        OnceAsync($"PricingPromotionCreated:{evt.PromotionId}:{evt.OccurredAt:O}",
            evt.TenantId, async () =>
            {
                var payload = JsonSerializer.Serialize(new
                {
                    promotionId = evt.PromotionId, code = evt.Code, name = evt.Name,
                    promotionType = evt.PromotionType, startsAt = evt.StartsAt,
                    endsAt = evt.EndsAt, status = evt.Status,
                    percentOff = evt.PercentOff, thresholdAmount = evt.ThresholdAmount,
                    amountOff = evt.AmountOff, buyQty = evt.BuyQty, getQty = evt.GetQty,
                    skuId = evt.RuleSkuId, stackable = evt.Stackable,
                });
                await Writer.ApplyAsync("ALL", MasterPackItem.Promotion, evt.PromotionId,
                    null, MasterChange.Upsert, payload, true, false, evt.StartsAt, ct);
            }, ct);

    // ---- Slice 10 Part B: customer device-pack producer ----

    private sealed record CustomerPackState(Guid CustomerId, string? Phone,
        string? FullName, string? Tier, int PointsBalance,
        decimal UdhaarLimit, decimal UdhaarBalance, bool MarketingConsent,
        string Status, DateTimeOffset SnapshotAt,
        Guid? MergedIntoCustomerId = null, bool Erased = false);

    private async Task<CustomerPackState?> CurrentCustomerAsync(Guid customerId,
        CancellationToken ct)
    {
        var item = await _pack.GetItemAsync("ALL", MasterPackItem.Customer,
            customerId, ct);
        if (item is null) return null;
        try
        {
            return JsonSerializer.Deserialize<CustomerPackState>(item.Payload,
                new JsonSerializerOptions(JsonSerializerDefaults.Web));
        }
        catch (JsonException) { return null; }
    }

    private async Task ApplyCustomerAsync(CustomerPackState state,
        string operation, bool forced, CancellationToken ct)
    {
        var payload = JsonSerializer.Serialize(state,
            new JsonSerializerOptions(JsonSerializerDefaults.Web));
        await Writer.ApplyAsync("ALL", MasterPackItem.Customer, state.CustomerId,
            null, operation, payload,
            operation == MasterChange.Upsert && state.Status == "ACTIVE",
            forced, null, ct);
    }

    /// <summary>Merge a partial update; returns false when the event is
    /// stale against the stored snapshot (out-of-order redelivery must
    /// never regress a balance). Tombstones always apply.</summary>
    private async Task MergeCustomerAsync(Guid customerId, DateTimeOffset at,
        Func<CustomerPackState, CustomerPackState> update, CancellationToken ct)
    {
        var current = await CurrentCustomerAsync(customerId, ct);
        if (current is { Erased: true }) return; // erased stays erased
        if (current is not null && at < current.SnapshotAt) return;
        var baseState = current ?? new CustomerPackState(customerId, null,
            null, null, 0, 0m, 0m, false, "ACTIVE", at);
        var next = update(baseState) with { SnapshotAt = at };
        await ApplyCustomerAsync(next, MasterChange.Upsert, false, ct);
    }

    public Task<Result> HandleAsync(CustomerCreated evt, CancellationToken ct = default) =>
        OnceAsync($"CustomerCreated:{evt.CustomerId}:{evt.OccurredAt:O}", evt.TenantId,
            () => MergeCustomerAsync(evt.CustomerId, evt.OccurredAt,
                s => s with
                {
                    Phone = evt.Phone ?? s.Phone, FullName = evt.FullName,
                    MarketingConsent = evt.MarketingConsent ?? s.MarketingConsent,
                    Status = "ACTIVE",
                }, ct), ct);

    public Task<Result> HandleAsync(CustomerUpdated evt, CancellationToken ct = default) =>
        OnceAsync($"CustomerUpdated:{evt.CustomerId}:{evt.OccurredAt:O}", evt.TenantId,
            () => MergeCustomerAsync(evt.CustomerId, evt.OccurredAt,
                s => s with
                {
                    Phone = evt.Phone ?? s.Phone, FullName = evt.FullName,
                    Status = evt.Status,
                    MarketingConsent = evt.MarketingConsent ?? s.MarketingConsent,
                }, ct), ct);

    public Task<Result> HandleAsync(CustomerTillSnapshotChanged evt,
        CancellationToken ct = default) =>
        OnceAsync($"CustomerTillSnapshotChanged:{evt.CustomerId}:{evt.OccurredAt:O}",
            evt.TenantId, async () =>
            {
                if (evt.IsErased)
                {
                    await ApplyCustomerAsync(new CustomerPackState(evt.CustomerId,
                        null, null, null, 0, 0m, 0m, false, "ERASED",
                        evt.OccurredAt, null, true),
                        MasterChange.Delete, true, ct);
                    return;
                }
                if (evt.MergedIntoCustomerId.HasValue)
                {
                    await ApplyCustomerAsync(new CustomerPackState(evt.CustomerId,
                        null, null, null, 0, 0m, 0m, false, "MERGED",
                        evt.OccurredAt, evt.MergedIntoCustomerId),
                        MasterChange.Block, true, ct);
                    return;
                }
                await MergeCustomerAsync(evt.CustomerId, evt.OccurredAt,
                    _ => new CustomerPackState(evt.CustomerId, evt.Phone,
                        evt.FullName, evt.Tier, evt.PointsBalance,
                        evt.UdhaarLimit, evt.UdhaarBalance,
                        evt.MarketingConsent, evt.Status, evt.OccurredAt), ct);
            }, ct);

    public Task<Result> HandleAsync(CustomerConsentChanged evt,
        CancellationToken ct = default) =>
        OnceAsync($"CustomerConsentChanged:{evt.CustomerId}:{evt.OccurredAt:O}",
            evt.TenantId,
            () => MergeCustomerAsync(evt.CustomerId, evt.OccurredAt,
                s => s with { MarketingConsent = evt.MarketingConsent }, ct), ct);

    public Task<Result> HandleAsync(CustomerMerged evt, CancellationToken ct = default) =>
        OnceAsync($"CustomerMerged:{evt.LoserCustomerId}:{evt.OccurredAt:O}",
            evt.TenantId, async () =>
            {
                // Loser tombstone carries the survivor pointer so an
                // offline till resolves to the survivor, never sells
                // against the dead identity. Survivor balance refreshes
                // via its snapshot event (emitted by Customer on merge).
                await ApplyCustomerAsync(new CustomerPackState(evt.LoserCustomerId,
                    null, null, null, 0, 0m, 0m, false, "MERGED",
                    evt.OccurredAt, evt.SurvivorCustomerId),
                    MasterChange.Block, true, ct);
            }, ct);

    public Task<Result> HandleAsync(CustomerErased evt, CancellationToken ct = default) =>
        OnceAsync($"CustomerErased:{evt.CustomerId}:{evt.OccurredAt:O}",
            evt.TenantId, async () =>
            {
                // Delete tombstone: the device must drop the PII copy.
                await ApplyCustomerAsync(new CustomerPackState(evt.CustomerId,
                    null, null, null, 0, 0m, 0m, false, "ERASED",
                    evt.OccurredAt, null, true),
                    MasterChange.Delete, true, ct);
            }, ct);

    private Task<Result> PointsBalanceAsync(Guid tenantId, Guid customerId,
        int balance, DateTimeOffset at, string eventName,
        CancellationToken ct) =>
        OnceAsync($"{eventName}:{customerId}:{at:O}", tenantId,
            () => MergeCustomerAsync(customerId, at,
                s => s with { PointsBalance = balance }, ct), ct);

    public Task<Result> HandleAsync(LoyaltyPointsEarned evt, CancellationToken ct = default) =>
        PointsBalanceAsync(evt.TenantId, evt.CustomerId, evt.Balance,
            evt.OccurredAt, nameof(LoyaltyPointsEarned), ct);

    public Task<Result> HandleAsync(LoyaltyPointsRedeemed evt, CancellationToken ct = default) =>
        PointsBalanceAsync(evt.TenantId, evt.CustomerId, evt.Balance,
            evt.OccurredAt, nameof(LoyaltyPointsRedeemed), ct);

    public Task<Result> HandleAsync(LoyaltyPointsAdjusted evt, CancellationToken ct = default) =>
        PointsBalanceAsync(evt.TenantId, evt.CustomerId, evt.Balance,
            evt.OccurredAt, nameof(LoyaltyPointsAdjusted), ct);

    public Task<Result> HandleAsync(LoyaltyPointsClawedBack evt, CancellationToken ct = default) =>
        PointsBalanceAsync(evt.TenantId, evt.CustomerId, evt.Balance,
            evt.OccurredAt, nameof(LoyaltyPointsClawedBack), ct);

    public Task<Result> HandleAsync(LoyaltyPointsExpired evt, CancellationToken ct = default) =>
        PointsBalanceAsync(evt.TenantId, evt.CustomerId, evt.Balance,
            evt.OccurredAt, nameof(LoyaltyPointsExpired), ct);

    public Task<Result> HandleAsync(LoyaltyTierChanged evt, CancellationToken ct = default) =>
        OnceAsync($"LoyaltyTierChanged:{evt.CustomerId}:{evt.OccurredAt:O}",
            evt.TenantId,
            () => MergeCustomerAsync(evt.CustomerId, evt.OccurredAt,
                s => s with { Tier = evt.NewTier, PointsBalance = evt.PointsBalance },
                ct), ct);

    public Task<Result> HandleAsync(CustomerCreditLimitChanged evt,
        CancellationToken ct = default) =>
        OnceAsync($"CustomerCreditLimitChanged:{evt.CustomerId}:{evt.OccurredAt:O}",
            evt.TenantId,
            () => MergeCustomerAsync(evt.CustomerId, evt.OccurredAt,
                s => s with { UdhaarLimit = evt.CreditLimit }, ct), ct);

    public Task<Result> HandleAsync(CustomerCreditDebited evt,
        CancellationToken ct = default) =>
        OnceAsync($"CustomerCreditDebited:{evt.CustomerId}:{evt.OccurredAt:O}",
            evt.TenantId,
            () => MergeCustomerAsync(evt.CustomerId, evt.OccurredAt,
                s => s with { UdhaarBalance = evt.BalanceDue }, ct), ct);

    public Task<Result> HandleAsync(CustomerCreditRepaid evt,
        CancellationToken ct = default) =>
        OnceAsync($"CustomerCreditRepaid:{evt.CustomerId}:{evt.OccurredAt:O}",
            evt.TenantId,
            () => MergeCustomerAsync(evt.CustomerId, evt.OccurredAt,
                s => s with { UdhaarBalance = evt.BalanceDue }, ct), ct);
}
