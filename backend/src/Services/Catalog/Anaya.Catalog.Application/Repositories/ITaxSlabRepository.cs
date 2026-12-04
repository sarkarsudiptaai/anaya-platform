using Anaya.Catalog.Domain;

namespace Anaya.Catalog.Application.Repositories;

/// <summary>Tax-slab repository. Uniqueness of (code, effective-from) is checked with <c>ExistsAsync</c>.</summary>
public interface ITaxSlabRepository : IRepository<TaxSlab>
{
}
