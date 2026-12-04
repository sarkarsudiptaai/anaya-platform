using Anaya.Inventory.Application.Repositories;
using Anaya.Inventory.Domain;

namespace Anaya.Inventory.Infrastructure.Repositories;

/// <summary>Aggregate repository for CycleCountLines.</summary>
public sealed class CycleCountLineRepository : EfRepository<CycleCountLine>, ICycleCountLineRepository
{
    public CycleCountLineRepository(InventoryDbContext db)
        : base(db)
    {
    }
}
