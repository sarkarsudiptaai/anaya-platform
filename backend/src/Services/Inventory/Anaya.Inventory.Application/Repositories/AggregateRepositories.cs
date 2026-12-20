using Anaya.Inventory.Domain;

namespace Anaya.Inventory.Application.Repositories;

public interface IBatchRepository : IRepository<Batch>
{
    Task<Batch?> GetForTenantAsync(Guid tenantId, Guid batchId, CancellationToken ct = default);
}

public interface IInventoryLedgerRepository : IRepository<InventoryLedger>
{
}

public interface IStockBalanceRepository : IRepository<StockBalance>
{
    /// <summary>
    /// The balance for one (SKU, store) pair — the hot path for every stock
    /// check and posting. Null when no movement has ever touched the pair.
    /// </summary>
    Task<StockBalance?> GetBySkuStoreAsync(Guid skuId, Guid storeId, CancellationToken ct = default);

    /// <summary>
    /// The consumer path: the same lookup, but for an explicit tenant. Background
    /// consumers run outside any HTTP request, so the ambient tenant provider
    /// falls back to the configured default tenant and the tenant filter would
    /// hide every other tenant's balance. The Infrastructure implementation
    /// MUST bypass the ambient filter (IgnoreQueryFilters) and filter on the
    /// given tenant explicitly — otherwise a consumer silently posts into the
    /// wrong tenant. Only the three event consumers use this method.
    /// </summary>
    Task<StockBalance?> GetBySkuStoreForTenantAsync(Guid tenantId, Guid skuId, Guid storeId,
        CancellationToken ct = default);
}

public interface IStockReservationRepository : IRepository<StockReservation>
{
}

public interface IStockAllocationRepository : IRepository<StockAllocation>
{
}

public interface IStockAdjustmentRepository : IRepository<StockAdjustment>
{
}

public interface ICycleCountRepository : IRepository<CycleCount>
{
}

public interface ICycleCountLineRepository : IRepository<CycleCountLine>
{
}

public interface IReasonCodeRepository : IRepository<ReasonCode>
{
}

public interface IBatchBalanceRepository : IRepository<BatchBalance>
{
    Task<BatchBalance?> GetAsync(Guid skuId, Guid storeId, Guid batchId, CancellationToken ct = default);
    Task<BatchBalance?> GetForTenantAsync(Guid tenantId, Guid skuId, Guid storeId, Guid batchId, CancellationToken ct = default);
}
public interface IStockValuationRepository : IRepository<StockValuation>
{
    Task<StockValuation?> GetAsync(Guid skuId, Guid storeId, CancellationToken ct = default);
    Task<StockValuation?> GetForTenantAsync(Guid tenantId, Guid skuId, Guid storeId, CancellationToken ct = default);
}
public interface ICogsSnapshotRepository : IRepository<CogsSnapshot> { }
public interface IAllocationPolicyRepository : IRepository<AllocationPolicy> { }

/// <summary>S-E8.8: cross-tenant expiry sweep source (worker has no ambient tenant).</summary>
public interface IExpiredReservationSweep
{
    Task<IReadOnlyList<StockReservation>> ListExpiredAllTenantsAsync(DateTimeOffset now, CancellationToken ct = default);
}
