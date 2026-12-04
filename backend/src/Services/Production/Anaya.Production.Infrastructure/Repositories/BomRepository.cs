using Anaya.Production.Application.Repositories;
using Anaya.Production.Domain;

namespace Anaya.Production.Infrastructure.Repositories;

/// <summary>Aggregate repository for Boms.</summary>
public sealed class BomRepository : EfRepository<Bom>, IBomRepository
{
    public BomRepository(ProductionDbContext db)
        : base(db)
    {
    }
}
