using Anaya.Catalog.Application.Repositories;
using Anaya.Catalog.Domain;

namespace Anaya.Catalog.Infrastructure.Repositories;

/// <summary>Aggregate repository for SKUs.</summary>
public sealed class SkuRepository : EfRepository<Sku>, ISkuRepository
{
    public SkuRepository(CatalogDbContext db)
        : base(db)
    {
    }
}
