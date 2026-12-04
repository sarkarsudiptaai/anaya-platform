using Anaya.Catalog.Application.Repositories;
using Anaya.Catalog.Domain;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Catalog.Infrastructure.Repositories;

/// <summary>
/// Aggregate repository for SKU unit conversions. The key is the composite
/// (SkuId, FromUomId, ToUomId) — <c>Id</c> is a plain column, so the base
/// <c>FindAsync(id)</c> lookup would fail on the key shape; look the row up
/// by its <c>Id</c> column instead. No handler calls this today (conversions
/// are only listed per SKU), but the lookup must still be correct if one does.
/// </summary>
public sealed class SkuUomConversionRepository : EfRepository<SkuUomConversion>, ISkuUomConversionRepository
{
    public SkuUomConversionRepository(CatalogDbContext db)
        : base(db)
    {
    }

    public override async Task<SkuUomConversion?> GetByIdAsync(Guid id, CancellationToken ct = default)
    {
        return await Set.FirstOrDefaultAsync(c => c.Id == id, ct);
    }
}
