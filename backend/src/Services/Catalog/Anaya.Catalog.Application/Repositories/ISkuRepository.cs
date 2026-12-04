using Anaya.Catalog.Domain;

namespace Anaya.Catalog.Application.Repositories;

/// <summary>SKU repository. Uniqueness of the SKU code is checked with <c>ExistsAsync</c>.</summary>
public interface ISkuRepository : IRepository<Sku>
{
}
