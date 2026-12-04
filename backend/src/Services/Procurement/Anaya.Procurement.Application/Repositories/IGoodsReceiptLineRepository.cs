using Anaya.Procurement.Domain;

namespace Anaya.Procurement.Application.Repositories;

/// <summary>Goods-receipt-line repository. Lines for a receipt are read with <c>ListAsync</c> on GrnId.</summary>
public interface IGoodsReceiptLineRepository : IRepository<GoodsReceiptLine>
{
}
