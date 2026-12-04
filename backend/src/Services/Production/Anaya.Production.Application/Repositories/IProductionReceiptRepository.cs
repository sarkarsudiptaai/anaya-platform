using Anaya.Production.Domain;

namespace Anaya.Production.Application.Repositories;

/// <summary>
/// Production-receipt repository. Receipts are listed by work order id.
/// </summary>
public interface IProductionReceiptRepository : IRepository<ProductionReceipt>
{
}
