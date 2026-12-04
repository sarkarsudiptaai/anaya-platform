using Anaya.Inventory.Application.Repositories;
using Anaya.Inventory.Domain;

namespace Anaya.Inventory.Infrastructure.Repositories;

/// <summary>Aggregate repository for Batches.</summary>
public sealed class BatchRepository : EfRepository<Batch>, IBatchRepository
{
    public BatchRepository(InventoryDbContext db)
        : base(db)
    {
    }
}
