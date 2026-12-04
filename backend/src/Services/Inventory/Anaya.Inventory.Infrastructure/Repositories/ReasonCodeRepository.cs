using Anaya.Inventory.Application.Repositories;
using Anaya.Inventory.Domain;

namespace Anaya.Inventory.Infrastructure.Repositories;

/// <summary>Aggregate repository for ReasonCodes.</summary>
public sealed class ReasonCodeRepository : EfRepository<ReasonCode>, IReasonCodeRepository
{
    public ReasonCodeRepository(InventoryDbContext db)
        : base(db)
    {
    }
}
