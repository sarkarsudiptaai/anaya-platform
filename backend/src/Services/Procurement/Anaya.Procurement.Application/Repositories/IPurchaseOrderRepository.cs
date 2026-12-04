using Anaya.Procurement.Domain;

namespace Anaya.Procurement.Application.Repositories;

/// <summary>
/// Purchase-order repository. Uniqueness of the PO number is checked with
/// <c>ExistsAsync</c>; idempotent replays are found with <c>ListAsync</c> on
/// the idempotency key (no extra lookup method — the Infrastructure repositories
/// are thin pass-throughs over the base interface).
/// </summary>
public interface IPurchaseOrderRepository : IRepository<PurchaseOrder>
{
}
