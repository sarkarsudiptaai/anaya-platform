using Anaya.Inventory.Application.Repositories;
using Anaya.Inventory.Domain;
using Microsoft.EntityFrameworkCore;
namespace Anaya.Inventory.Infrastructure.Repositories;
public sealed class BatchBalanceRepository : EfRepository<BatchBalance>, IBatchBalanceRepository
{
    public BatchBalanceRepository(InventoryDbContext db) : base(db) { }
    public async Task<BatchBalance?> GetAsync(Guid skuId, Guid storeId, Guid batchId, CancellationToken ct = default)
        => Set.Local.FirstOrDefault(b => b.SkuId == skuId && b.StoreId == storeId && b.BatchId == batchId)
           ?? await Set.FirstOrDefaultAsync(b => b.SkuId == skuId && b.StoreId == storeId && b.BatchId == batchId, ct);
    public async Task<BatchBalance?> GetForTenantAsync(Guid tenantId, Guid skuId, Guid storeId, Guid batchId, CancellationToken ct = default)
        => Set.Local.FirstOrDefault(b => b.TenantId == tenantId && b.SkuId == skuId && b.StoreId == storeId && b.BatchId == batchId)
           ?? await Set.IgnoreQueryFilters().FirstOrDefaultAsync(
               b => b.TenantId == tenantId && b.SkuId == skuId && b.StoreId == storeId && b.BatchId == batchId, ct);
}
public sealed class StockValuationRepository : EfRepository<StockValuation>, IStockValuationRepository
{
    public StockValuationRepository(InventoryDbContext db) : base(db) { }
    public async Task<StockValuation?> GetAsync(Guid skuId, Guid storeId, CancellationToken ct = default)
        => Set.Local.FirstOrDefault(v => v.SkuId == skuId && v.StoreId == storeId)
           ?? await Set.FirstOrDefaultAsync(v => v.SkuId == skuId && v.StoreId == storeId, ct);
    public async Task<StockValuation?> GetForTenantAsync(Guid tenantId, Guid skuId, Guid storeId, CancellationToken ct = default)
        => Set.Local.FirstOrDefault(v => v.TenantId == tenantId && v.SkuId == skuId && v.StoreId == storeId)
           ?? await Set.IgnoreQueryFilters().FirstOrDefaultAsync(
               v => v.TenantId == tenantId && v.SkuId == skuId && v.StoreId == storeId, ct);
}
public sealed class CogsSnapshotRepository : EfRepository<CogsSnapshot>, ICogsSnapshotRepository
{
    public CogsSnapshotRepository(InventoryDbContext db) : base(db) { }
}
public sealed class AllocationPolicyRepository : EfRepository<AllocationPolicy>, IAllocationPolicyRepository
{
    public AllocationPolicyRepository(InventoryDbContext db) : base(db) { }
}
