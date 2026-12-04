using Anaya.Production.Domain;

namespace Anaya.Production.Application.Repositories;

/// <summary>
/// Production-cost repository. One cost record per work order — the handler
/// checks <c>ExistsAsync</c> on the work order id before recording.
/// </summary>
public interface IProductionCostRepository : IRepository<ProductionCost>
{
}
