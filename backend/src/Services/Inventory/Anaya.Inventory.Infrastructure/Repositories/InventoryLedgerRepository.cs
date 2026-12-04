using Anaya.Inventory.Application.Repositories;
using Anaya.Inventory.Domain;

namespace Anaya.Inventory.Infrastructure.Repositories;

/// <summary>Aggregate repository for the append-only InventoryLedger.</summary>
public sealed class InventoryLedgerRepository : EfRepository<InventoryLedger>, IInventoryLedgerRepository
{
    public InventoryLedgerRepository(InventoryDbContext db)
        : base(db)
    {
    }
}
