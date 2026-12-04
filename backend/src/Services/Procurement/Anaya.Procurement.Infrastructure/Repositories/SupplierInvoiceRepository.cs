using Anaya.Procurement.Application.Repositories;
using Anaya.Procurement.Domain;

namespace Anaya.Procurement.Infrastructure.Repositories;

/// <summary>Aggregate repository for SupplierInvoices.</summary>
public sealed class SupplierInvoiceRepository : EfRepository<SupplierInvoice>, ISupplierInvoiceRepository
{
    public SupplierInvoiceRepository(ProcurementDbContext db)
        : base(db)
    {
    }
}
