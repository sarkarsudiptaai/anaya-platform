using Anaya.Procurement.Application.Repositories;
using Anaya.Procurement.Domain;

namespace Anaya.Procurement.Infrastructure.Repositories;

/// <summary>Aggregate repository for SupplierReturns.</summary>
public sealed class SupplierReturnRepository : EfRepository<SupplierReturn>, ISupplierReturnRepository
{
    public SupplierReturnRepository(ProcurementDbContext db)
        : base(db)
    {
    }
}
