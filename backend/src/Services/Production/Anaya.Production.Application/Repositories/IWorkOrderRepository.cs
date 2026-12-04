using Anaya.Production.Domain;

namespace Anaya.Production.Application.Repositories;

/// <summary>
/// Work-order repository. Uniqueness of the WO number is checked with
/// <c>ExistsAsync</c>; idempotent replays are found with <c>ListAsync</c> on
/// the idempotency key (no extra lookup method — Infrastructure repositories
/// are thin pass-throughs over the base interface).
/// </summary>
public interface IWorkOrderRepository : IRepository<WorkOrder>
{
}
