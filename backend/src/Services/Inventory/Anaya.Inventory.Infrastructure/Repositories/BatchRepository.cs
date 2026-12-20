using Anaya.Inventory.Application.Repositories;
using Anaya.Inventory.Domain;
using Microsoft.EntityFrameworkCore;
namespace Anaya.Inventory.Infrastructure.Repositories;
/// <summary>Aggregate repository for Batches.</summary>
public sealed class BatchRepository : EfRepository<Batch>, IBatchRepository
{
    public BatchRepository(InventoryDbContext db) : base(db) { }
    public async Task<Batch?> GetForTenantAsync(Guid tenantId, Guid batchId, CancellationToken ct = default)
        => Set.Local.FirstOrDefault(b => b.TenantId == tenantId && b.Id == batchId)
           ?? await Set.IgnoreQueryFilters().FirstOrDefaultAsync(
               b => b.TenantId == tenantId && b.Id == batchId, ct);
}
