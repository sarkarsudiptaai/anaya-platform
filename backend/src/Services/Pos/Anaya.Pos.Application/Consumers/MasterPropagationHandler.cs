using System.Text.Json;
using Anaya.Pos.Application.Repositories;
using Anaya.Pos.Domain;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;

namespace Anaya.Pos.Application.Consumers;

/// <summary>
/// Master propagation into the POS pack (S-E3.5): Catalog SKU/category/UoM/
/// tax and Pricing price/promotion events upsert the pack projection and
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
                });
                await Writer.ApplyAsync("ALL", MasterPackItem.Promotion, evt.PromotionId,
                    null, MasterChange.Upsert, payload, true, false, evt.StartsAt, ct);
            }, ct);
}
