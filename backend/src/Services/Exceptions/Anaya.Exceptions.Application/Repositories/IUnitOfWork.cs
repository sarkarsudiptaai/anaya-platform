namespace Anaya.Exceptions.Application.Repositories;

/// <summary>
/// Unit of work is the DbContext: one method, implemented by the DbContext
/// itself (registered scoped-from-concrete in Infrastructure, the same trick
/// Planning uses for <c>IPlanningDbContext</c>).
/// </summary>
public interface IUnitOfWork
{
    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}
