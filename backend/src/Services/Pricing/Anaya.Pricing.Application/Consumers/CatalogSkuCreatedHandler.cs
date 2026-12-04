using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;

namespace Anaya.Pricing.Application;

/// <summary>
/// First real consumer of CatalogSkuCreated — this closes the leg the
/// Catalog exit check could not prove (no consumer existed then).
/// Pricing keeps no copy of the SKU: sku_id stays a plain uuid reference,
/// exactly as the SQL design says. The inbox row is the proof of receipt,
/// recorded idempotently so a redelivery is a no-op.
/// </summary>
public sealed class CatalogSkuCreatedHandler(IInboxStore inbox)
{
    public async Task<Result> HandleAsync(CatalogSkuCreated evt, CancellationToken ct = default)
    {
        var eventId = $"CatalogSkuCreated:{evt.SkuId}:{evt.OccurredAt:O}";
        await inbox.TryRecordAsync(eventId, evt.TenantId, ct);
        return Result.Success();
    }
}
