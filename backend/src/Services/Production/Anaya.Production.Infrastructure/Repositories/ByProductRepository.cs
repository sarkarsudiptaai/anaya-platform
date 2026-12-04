using Anaya.Production.Application.Repositories;
using Anaya.Production.Domain;

namespace Anaya.Production.Infrastructure.Repositories;

/// <summary>Aggregate repository for ByProducts.</summary>
public sealed class ByProductRepository : EfRepository<ByProduct>, IByProductRepository
{
    public ByProductRepository(ProductionDbContext db)
        : base(db)
    {
    }
}
