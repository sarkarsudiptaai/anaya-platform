using Anaya.Production.Application.Repositories;
using Anaya.Production.Domain;

namespace Anaya.Production.Infrastructure.Repositories;

/// <summary>Aggregate repository for SubcontractOrders.</summary>
public sealed class SubcontractOrderRepository : EfRepository<SubcontractOrder>, ISubcontractOrderRepository
{
    public SubcontractOrderRepository(ProductionDbContext db)
        : base(db)
    {
    }
}
