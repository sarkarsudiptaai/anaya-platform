using Anaya.Inventory.Application.Repositories;
using Anaya.Inventory.Domain;

namespace Anaya.Inventory.Infrastructure.Repositories;

/// <summary>Aggregate repository for CycleCounts.</summary>
public sealed class CycleCountRepository : EfRepository<CycleCount>, ICycleCountRepository
{
    public CycleCountRepository(InventoryDbContext db)
        : base(db)
    {
    }
}
