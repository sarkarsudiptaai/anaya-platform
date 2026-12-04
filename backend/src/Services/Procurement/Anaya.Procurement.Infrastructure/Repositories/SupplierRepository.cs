using Anaya.Procurement.Application.Repositories;
using Anaya.Procurement.Domain;

namespace Anaya.Procurement.Infrastructure.Repositories;

/// <summary>Aggregate repository for Suppliers.</summary>
public sealed class SupplierRepository : EfRepository<Supplier>, ISupplierRepository
{
    public SupplierRepository(ProcurementDbContext db)
        : base(db)
    {
    }
}
