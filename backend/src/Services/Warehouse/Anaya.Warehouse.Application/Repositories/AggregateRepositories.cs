using Anaya.Warehouse.Domain;

namespace Anaya.Warehouse.Application.Repositories;

public interface IWarehouseRepository : IRepository<Domain.Warehouse>
{
}

public interface IStorageLocationRepository : IRepository<StorageLocation>
{
}

public interface IPutawayRepository : IRepository<Putaway>
{
}

public interface IPutawayLineRepository : IRepository<PutawayLine>
{
}

public interface IPickRepository : IRepository<Pick>
{
}

public interface IPickLineRepository : IRepository<PickLine>
{
}

public interface IStockTransferRepository : IRepository<StockTransfer>
{
}

public interface IStockTransferLineRepository : IRepository<StockTransferLine>
{
}

public interface ILocationBalanceRepository : IRepository<LocationBalance>
{
    Task<LocationBalance?> GetAsync(Guid warehouseId, Guid locationId, Guid skuId, CancellationToken ct = default);
}

public interface IShortPickExceptionRepository : IRepository<ShortPickException>
{
}
