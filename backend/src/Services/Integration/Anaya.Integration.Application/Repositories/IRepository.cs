using System.Linq.Expressions;
using Anaya.Shared.Kernel;

namespace Anaya.Integration.Application.Repositories;

/// <summary>
/// Generic repository over the EF Core context. Implementations live in
/// Infrastructure (<c>EfRepository&lt;T&gt;</c> over <c>IIntegrationDbContext</c>).
/// No <c>IQueryable&lt;T&gt;</c> leaks out: reads go through these methods only.
/// <c>ListAsync</c> orders deterministically by CreatedAt, then Id.
/// Repositories NEVER call SaveChanges — the handler saves once, so the entity
/// change and the outbox row commit or roll back together.
/// </summary>
public interface IRepository<T> where T : class
{
    Task<T?> GetByIdAsync(Guid id, CancellationToken ct = default);

    Task<bool> ExistsAsync(Expression<Func<T, bool>> predicate, CancellationToken ct = default);

    Task<PagedResult<T>> ListAsync(Expression<Func<T, bool>>? predicate, PaginationParams paging,
        CancellationToken ct = default);

    void Add(T entity);

    void Remove(T entity);
}
