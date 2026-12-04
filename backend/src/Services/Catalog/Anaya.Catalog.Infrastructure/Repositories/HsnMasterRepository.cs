using Anaya.Catalog.Application.Repositories;
using Anaya.Catalog.Domain;

namespace Anaya.Catalog.Infrastructure.Repositories;

/// <summary>Aggregate repository for HSN masters.</summary>
public sealed class HsnMasterRepository : EfRepository<HsnMaster>, IHsnMasterRepository
{
    public HsnMasterRepository(CatalogDbContext db)
        : base(db)
    {
    }
}
