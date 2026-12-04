using Anaya.Procurement.Domain;

namespace Anaya.Procurement.Application.Repositories;

/// <summary>Supplier-invoice repository. Uniqueness of the invoice number (per tenant) is checked with <c>ExistsAsync</c>.</summary>
public interface ISupplierInvoiceRepository : IRepository<SupplierInvoice>
{
}
