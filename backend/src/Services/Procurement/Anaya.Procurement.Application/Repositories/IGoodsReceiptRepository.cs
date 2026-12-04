using Anaya.Procurement.Domain;

namespace Anaya.Procurement.Application.Repositories;

/// <summary>
/// Goods-receipt repository. Uniqueness of the GRN number is checked with
/// <c>ExistsAsync</c>; idempotent replays are found with <c>ListAsync</c> on
/// the idempotency key.
/// </summary>
public interface IGoodsReceiptRepository : IRepository<GoodsReceipt>
{
}
