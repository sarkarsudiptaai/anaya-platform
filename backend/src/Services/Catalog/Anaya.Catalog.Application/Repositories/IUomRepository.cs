using Anaya.Catalog.Domain;

namespace Anaya.Catalog.Application.Repositories;

/// <summary>Unit-of-measure repository. Uniqueness of the UoM code is checked with <c>ExistsAsync</c>.</summary>
public interface IUomRepository : IRepository<Uom>
{
}
