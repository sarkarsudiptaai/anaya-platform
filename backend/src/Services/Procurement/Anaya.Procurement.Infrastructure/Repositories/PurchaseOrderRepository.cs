using Anaya.Procurement.Application.Repositories;
using Anaya.Procurement.Domain;

namespace Anaya.Procurement.Infrastructure.Repositories;

/// <summary>Aggregate repository for PurchaseOrders.</summary>
public sealed class PurchaseOrderRepository : EfRepository<PurchaseOrder>, IPurchaseOrderRepository
{
    public PurchaseOrderRepository(ProcurementDbContext db)
        : base(db)
    {
    }
}
