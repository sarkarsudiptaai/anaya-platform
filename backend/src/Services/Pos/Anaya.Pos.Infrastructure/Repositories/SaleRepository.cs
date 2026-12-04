using Anaya.Pos.Application.Repositories;
using Anaya.Pos.Domain;

namespace Anaya.Pos.Infrastructure.Repositories;

/// <summary>Aggregate repository for Sales.</summary>
public sealed class SaleRepository : EfRepository<Sale>, ISaleRepository
{
    public SaleRepository(PosDbContext db)
        : base(db)
    {
    }
}
