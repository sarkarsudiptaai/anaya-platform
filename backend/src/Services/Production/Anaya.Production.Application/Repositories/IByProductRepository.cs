using Anaya.Production.Domain;

namespace Anaya.Production.Application.Repositories;

/// <summary>
/// By-product repository. By-products are listed by work order id.
/// </summary>
public interface IByProductRepository : IRepository<ByProduct>
{
}
