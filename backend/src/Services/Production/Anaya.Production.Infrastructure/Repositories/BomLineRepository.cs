using Anaya.Production.Application.Repositories;
using Anaya.Production.Domain;

namespace Anaya.Production.Infrastructure.Repositories;

/// <summary>Aggregate repository for BomLines.</summary>
public sealed class BomLineRepository : EfRepository<BomLine>, IBomLineRepository
{
    public BomLineRepository(ProductionDbContext db)
        : base(db)
    {
    }
}
