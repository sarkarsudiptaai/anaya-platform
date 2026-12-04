using System.Linq.Expressions;
using Anaya.Shared.Kernel;

namespace Anaya.Reporting.Application.Repositories;

/// <summary>
/// Generic repository over a Mongo collection. Implementations live in
/// Infrastructure (<c>MongoRepository&lt;T&gt;</c> over
/// <c>IMongoCollection&lt;T&gt;</c>). No <c>IQueryable&lt;T&gt;</c> leaks out:
/// reads go through these methods only. <c>ListAsync</c> orders
/// deterministically by CreatedAt, then Id. Repositories NEVER call
/// SaveChanges — the handler saves once, so the entity change and the
/// outbox row commit or roll back together (where the driver supports
/// transactions; otherwise each call is its own write and the inbox row
/// is written first — see REPORTING_DESIGN_SPEC.md §5).
///
/// One deviation from the EF Core services, forced by Mongo: there is no
/// change tracker, so a mutated document is only persisted through
/// <see cref="Update"/> — Infrastructure implements it as a ReplaceOne
/// on the document id. Handlers must call <see cref="Update"/> after
/// mutating a loaded document; <see cref="Add"/> only inserts.
/// </summary>
public interface IRepository<T> where T : class
{
    Task<T?> GetByIdAsync(Guid id, CancellationToken ct = default);

    Task<bool> ExistsAsync(Expression<Func<T, bool>> predicate, CancellationToken ct = default);

    Task<PagedResult<T>> ListAsync(Expression<Func<T, bool>>? predicate, PaginationParams paging,
        CancellationToken ct = default);

    void Add(T entity);

    void Update(T entity);

    void Remove(T entity);
}
