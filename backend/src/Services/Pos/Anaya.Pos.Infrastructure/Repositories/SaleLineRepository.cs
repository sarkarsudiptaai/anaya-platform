using Anaya.Pos.Application.Repositories;
using Anaya.Pos.Domain;

namespace Anaya.Pos.Infrastructure.Repositories;

/// <summary>Aggregate repository for SaleLines.</summary>
public sealed class SaleLineRepository : EfRepository<SaleLine>, ISaleLineRepository
{
    public SaleLineRepository(PosDbContext db)
        : base(db)
    {
    }
}
