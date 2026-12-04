using Anaya.Catalog.Domain;

namespace Anaya.Catalog.Application.Repositories;

/// <summary>Brand repository. Uniqueness of the brand name is checked with <c>ExistsAsync</c>.</summary>
public interface IBrandRepository : IRepository<Brand>
{
}
