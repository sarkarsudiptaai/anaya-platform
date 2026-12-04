using Anaya.Production.Application.Repositories;
using Anaya.Production.Domain;

namespace Anaya.Production.Infrastructure.Repositories;

/// <summary>Aggregate repository for ProductionReceipts.</summary>
public sealed class ProductionReceiptRepository : EfRepository<ProductionReceipt>, IProductionReceiptRepository
{
    public ProductionReceiptRepository(ProductionDbContext db)
        : base(db)
    {
    }
}
