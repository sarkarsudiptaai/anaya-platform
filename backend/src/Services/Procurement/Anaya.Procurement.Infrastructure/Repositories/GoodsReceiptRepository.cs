using Anaya.Procurement.Application.Repositories;
using Anaya.Procurement.Domain;

namespace Anaya.Procurement.Infrastructure.Repositories;

/// <summary>Aggregate repository for GoodsReceipts.</summary>
public sealed class GoodsReceiptRepository : EfRepository<GoodsReceipt>, IGoodsReceiptRepository
{
    public GoodsReceiptRepository(ProcurementDbContext db)
        : base(db)
    {
    }
}
