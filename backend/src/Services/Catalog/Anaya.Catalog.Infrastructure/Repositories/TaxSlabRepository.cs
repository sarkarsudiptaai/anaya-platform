using Anaya.Catalog.Application.Repositories;
using Anaya.Catalog.Domain;

namespace Anaya.Catalog.Infrastructure.Repositories;

/// <summary>Aggregate repository for tax slabs.</summary>
public sealed class TaxSlabRepository : EfRepository<TaxSlab>, ITaxSlabRepository
{
    public TaxSlabRepository(CatalogDbContext db)
        : base(db)
    {
    }
}
