using Anaya.Returns.Domain;

namespace Anaya.Returns.Application.Repositories;

public interface IReturnRepository : IRepository<Return>
{
}

public interface IReturnLineRepository : IRepository<ReturnLine>
{
}

public interface IInspectionRepository : IRepository<Inspection>
{
}

public interface IRefundRepository : IRepository<Refund>
{
}

public interface IExchangeRepository : IRepository<Exchange>
{
}
