using Anaya.Catalog.Domain;

namespace Anaya.Catalog.Application.Repositories;

/// <summary>SKU-variant repository. Uniqueness of (group, SKU, attribute name) is checked with <c>ExistsAsync</c>.</summary>
public interface ISkuVariantRepository : IRepository<SkuVariant>
{
}
