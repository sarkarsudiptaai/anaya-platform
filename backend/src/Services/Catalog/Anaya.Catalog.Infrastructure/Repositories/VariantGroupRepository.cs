using Anaya.Catalog.Application.Repositories;
using Anaya.Catalog.Domain;

namespace Anaya.Catalog.Infrastructure.Repositories;

/// <summary>Aggregate repository for variant groups.</summary>
public sealed class VariantGroupRepository : EfRepository<VariantGroup>, IVariantGroupRepository
{
    public VariantGroupRepository(CatalogDbContext db)
        : base(db)
    {
    }
}
