using Anaya.Production.Application.Repositories;
using Anaya.Production.Domain;

namespace Anaya.Production.Infrastructure.Repositories;

/// <summary>Aggregate repository for WorkOrders.</summary>
public sealed class WorkOrderRepository : EfRepository<WorkOrder>, IWorkOrderRepository
{
    public WorkOrderRepository(ProductionDbContext db)
        : base(db)
    {
    }
}
