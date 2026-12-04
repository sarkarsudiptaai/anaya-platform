using Anaya.Catalog.Domain;

namespace Anaya.Catalog.Application.Repositories;

/// <summary>Category repository. Uniqueness of the category code is checked with <c>ExistsAsync</c>.</summary>
public interface ICategoryRepository : IRepository<Category>
{
}
