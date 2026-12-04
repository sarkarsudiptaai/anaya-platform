using Anaya.Procurement.Domain;

namespace Anaya.Procurement.Application.Repositories;

/// <summary>Supplier repository. Uniqueness of the supplier code is checked with <c>ExistsAsync</c>.</summary>
public interface ISupplierRepository : IRepository<Supplier>
{
}
