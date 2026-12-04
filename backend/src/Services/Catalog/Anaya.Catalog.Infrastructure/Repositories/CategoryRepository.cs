using Anaya.Catalog.Application.Repositories;
using Anaya.Catalog.Domain;

namespace Anaya.Catalog.Infrastructure.Repositories;

/// <summary>Aggregate repository for categories.</summary>
public sealed class CategoryRepository : EfRepository<Category>, ICategoryRepository
{
    public CategoryRepository(CatalogDbContext db)
        : base(db)
    {
    }
}
