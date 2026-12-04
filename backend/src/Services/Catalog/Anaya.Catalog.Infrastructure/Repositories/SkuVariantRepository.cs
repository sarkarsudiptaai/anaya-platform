using Anaya.Catalog.Application.Repositories;
using Anaya.Catalog.Domain;

namespace Anaya.Catalog.Infrastructure.Repositories;

/// <summary>Aggregate repository for SKU variants.</summary>
public sealed class SkuVariantRepository : EfRepository<SkuVariant>, ISkuVariantRepository
{
    public SkuVariantRepository(CatalogDbContext db)
        : base(db)
    {
    }
}
