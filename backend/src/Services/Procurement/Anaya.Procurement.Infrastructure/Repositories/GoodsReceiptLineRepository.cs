using Anaya.Procurement.Application.Repositories;
using Anaya.Procurement.Domain;

namespace Anaya.Procurement.Infrastructure.Repositories;

/// <summary>Aggregate repository for GoodsReceiptLines.</summary>
public sealed class GoodsReceiptLineRepository : EfRepository<GoodsReceiptLine>, IGoodsReceiptLineRepository
{
    public GoodsReceiptLineRepository(ProcurementDbContext db)
        : base(db)
    {
    }
}
