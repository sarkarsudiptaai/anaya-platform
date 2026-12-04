using Anaya.Pos.Domain;

namespace Anaya.Pos.Application.Repositories;

public interface IDaySessionRepository : IRepository<DaySession>
{
}

public interface ISaleRepository : IRepository<Sale>
{
}

public interface ISaleLineRepository : IRepository<SaleLine>
{
}

public interface ISalePaymentRepository : IRepository<SalePayment>
{
}

public interface IVoidRepository : IRepository<Domain.Void>
{
}

public interface IOfflineSyncQueueRepository : IRepository<OfflineSyncQueue>
{
}

public interface ISyncConflictRepository : IRepository<SyncConflict>
{
}
