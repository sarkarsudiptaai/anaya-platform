using System.Linq.Expressions;
using Anaya.Integration.Application.Repositories;
using Anaya.Shared.Kernel;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Integration.Infrastructure.Repositories;

/// <summary>
/// Generic EF Core repository over the Integration DbContext. Repositories NEVER call
/// SaveChanges — the handler saves once, so the entity change and the outbox row
/// commit or roll back together. Ordering is deterministic: CreatedAt, then Id.
///
/// NOTE: Integration's <c>IRepository&lt;T&gt;</c> is <c>where T : class</c> (no
/// <c>IHasCreatedAt</c> constraint, unlike Customer's), so the CreatedAt
/// ordering goes through <c>EF.Property&lt;DateTimeOffset&gt;</c> here instead
/// of a property access.
/// </summary>
public class EfRepository<T> : IRepository<T>
    where T : class
{
    protected readonly IntegrationDbContext Db;
    protected readonly DbSet<T> Set;

    public EfRepository(IntegrationDbContext db)
    {
        Db = db;
        Set = db.Set<T>();
    }

    public virtual async Task<T?> GetByIdAsync(Guid id, CancellationToken ct = default)
    {
        return await Set.FindAsync(new object[] { id }, ct);
    }

    public async Task<bool> ExistsAsync(Expression<Func<T, bool>> predicate, CancellationToken ct = default)
    {
        return await Set.AnyAsync(predicate, ct);
    }

    public async Task<PagedResult<T>> ListAsync(Expression<Func<T, bool>>? predicate, PaginationParams paging,
        CancellationToken ct = default)
    {
        var query = predicate is null ? Set.AsQueryable() : Set.Where(predicate);
        var total = await query.CountAsync(ct);
        var items = await query
            .OrderBy(e => EF.Property<DateTimeOffset>(e, "CreatedAt"))
            .ThenBy(e => EF.Property<Guid>(e, "Id"))
            .Skip((paging.NormalizedPage - 1) * paging.NormalizedPageSize)
            .Take(paging.NormalizedPageSize)
            .ToListAsync(ct);
        return new PagedResult<T>(items, paging.NormalizedPage, paging.NormalizedPageSize, total);
    }

    public void Add(T entity) => Set.Add(entity);

    public void Remove(T entity) => Set.Remove(entity);
}
