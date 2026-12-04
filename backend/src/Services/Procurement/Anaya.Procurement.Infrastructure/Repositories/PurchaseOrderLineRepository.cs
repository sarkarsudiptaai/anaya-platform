using Anaya.Procurement.Application.Repositories;
using Anaya.Procurement.Domain;

namespace Anaya.Procurement.Infrastructure.Repositories;

/// <summary>Aggregate repository for PurchaseOrderLines.</summary>
public sealed class PurchaseOrderLineRepository : EfRepository<PurchaseOrderLine>, IPurchaseOrderLineRepository
{
    public PurchaseOrderLineRepository(ProcurementDbContext db)
        : base(db)
    {
    }
}
