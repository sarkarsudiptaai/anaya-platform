namespace Anaya.Integration.Application.Repositories;

/// <summary>
/// Unit of work is the DbContext: one method, implemented by the DbContext
/// itself (registered scoped-from-concrete in Infrastructure, the same trick
/// Exceptions uses for <c>IExceptionsDbContext</c>).
/// </summary>
public interface IUnitOfWork
{
    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}
