using Anaya.Procurement.Domain;

namespace Anaya.Procurement.Application.Repositories;

/// <summary>Purchase-order-line repository. Lines for an order are read with <c>ListAsync</c> on PoId.</summary>
public interface IPurchaseOrderLineRepository : IRepository<PurchaseOrderLine>
{
}
