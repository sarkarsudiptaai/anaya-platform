namespace Anaya.Warehouse.Application.Repositories;

/// <summary>
/// Unit of work is the DbContext: one method, implemented by the DbContext
/// itself (registered scoped-from-concrete in Infrastructure, the same trick
/// Production uses for <c>IProductionDbContext</c>).
/// </summary>
public interface IUnitOfWork
{
    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}
