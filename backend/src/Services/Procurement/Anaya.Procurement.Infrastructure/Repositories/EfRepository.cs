using System.Linq.Expressions;
using Anaya.Procurement.Application.Repositories;
using Anaya.Procurement.Domain;
using Anaya.Shared.Kernel;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Procurement.Infrastructure.Repositories;

/// <summary>
/// Generic EF Core repository over the procurement DbContext. Repositories NEVER call
/// SaveChanges — the handler saves once, so the entity change and the outbox row
/// commit or roll back together. Ordering is deterministic: CreatedAt, then Id.
/// </summary>
public class EfRepository<T> : IRepository<T>
    where T : class, IHasCreatedAt
{
    protected readonly ProcurementDbContext Db;
    protected readonly DbSet<T> Set;

    public EfRepository(ProcurementDbContext db)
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
            .OrderBy(e => e.CreatedAt)
            .ThenBy(e => EF.Property<Guid>(e, "Id"))
            .Skip((paging.NormalizedPage - 1) * paging.NormalizedPageSize)
            .Take(paging.NormalizedPageSize)
            .ToListAsync(ct);
        return new PagedResult<T>(items, paging.NormalizedPage, paging.NormalizedPageSize, total);
    }

    public void Add(T entity) => Set.Add(entity);

    public void Remove(T entity) => Set.Remove(entity);
}
