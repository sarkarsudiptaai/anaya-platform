using Anaya.Catalog.Application.Repositories;
using Anaya.Catalog.Domain;

namespace Anaya.Catalog.Infrastructure.Repositories;

/// <summary>Aggregate repository for brands.</summary>
public sealed class BrandRepository : EfRepository<Brand>, IBrandRepository
{
    public BrandRepository(CatalogDbContext db)
        : base(db)
    {
    }
}
