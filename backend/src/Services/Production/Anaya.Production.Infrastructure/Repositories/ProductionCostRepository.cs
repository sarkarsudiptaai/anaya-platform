using Anaya.Production.Application.Repositories;
using Anaya.Production.Domain;

namespace Anaya.Production.Infrastructure.Repositories;

/// <summary>Aggregate repository for ProductionCosts.</summary>
public sealed class ProductionCostRepository : EfRepository<ProductionCost>, IProductionCostRepository
{
    public ProductionCostRepository(ProductionDbContext db)
        : base(db)
    {
    }
}
