using Anaya.Catalog.Application.Repositories;
using Anaya.Catalog.Domain;

namespace Anaya.Catalog.Infrastructure.Repositories;

/// <summary>Aggregate repository for units of measure.</summary>
public sealed class UomRepository : EfRepository<Uom>, IUomRepository
{
    public UomRepository(CatalogDbContext db)
        : base(db)
    {
    }
}
