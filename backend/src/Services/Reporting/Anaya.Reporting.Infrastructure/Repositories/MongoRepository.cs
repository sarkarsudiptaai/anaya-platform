using System.Linq.Expressions;
using Anaya.Reporting.Application.Repositories;
using Anaya.Reporting.Domain;
using Anaya.Shared.Kernel;
using MongoDB.Bson.Serialization;
using MongoDB.Driver;

namespace Anaya.Reporting.Infrastructure.Repositories;

/// <summary>
/// Generic Mongo repository over one collection. Repositories NEVER call
/// SaveChanges — there is none: each call is its own write (spec §5), so
/// <see cref="Add"/> inserts immediately, <see cref="Update"/> replaces
/// the document immediately, and <see cref="Remove"/> deletes immediately.
///
/// The tenant filter is enforced here, in the base — every read and every
/// write filters <c>TenantId</c> explicitly (there is no EF query filter in
/// Mongo). A document from another tenant can never be read, replaced or
/// deleted through this class.
///
/// Stamping mirrors the EF services' SaveChanges: on insert the tenant is
/// filled from the ambient provider when empty, CreatedAt/UpdatedAt are
/// now and Version is 1; on replace UpdatedAt is now and Version
/// increments. The document id element name is resolved through the class
/// map (a property named <c>Id</c> maps to <c>_id</c> by the driver's
/// default convention) rather than hard-coded.
/// </summary>
public class MongoRepository<T> : IRepository<T>
    where T : class, IAuditable
{
    protected readonly ReportingDbContext Db;
    protected readonly IMongoCollection<T> Collection;
    private readonly ITenantProvider _tenant;

    // The BSON element name of the Id property (default convention: "_id").
    private static readonly string IdElementName =
        BsonClassMap.LookupClassMap(typeof(T)).GetMemberMap("Id").ElementName;

    public MongoRepository(ReportingDbContext db, ITenantProvider tenant)
    {
        Db = db;
        _tenant = tenant;
        Collection = ResolveCollection(db);
    }

    /// <summary>Maps the entity type to its collection on the DbContext.</summary>
    private static IMongoCollection<T> ResolveCollection(ReportingDbContext db)
    {
        // One branch per aggregate: the collection names are the spec's §2
        // names, and the compiler proves every IRepository<T> has one.
        if (typeof(T) == typeof(KpiDefinition))
        {
            return (IMongoCollection<T>)(object)db.KpiDefinitions;
        }

        if (typeof(T) == typeof(ReportDefinition))
        {
            return (IMongoCollection<T>)(object)db.ReportDefinitions;
        }

        if (typeof(T) == typeof(KpiValue))
        {
            return (IMongoCollection<T>)(object)db.KpiValues;
        }

        if (typeof(T) == typeof(ReportSnapshot))
        {
            return (IMongoCollection<T>)(object)db.ReportSnapshots;
        }

        if (typeof(T) == typeof(Dashboard))
        {
            return (IMongoCollection<T>)(object)db.Dashboards;
        }

        if (typeof(T) == typeof(ReportSchedule))
        {
            return (IMongoCollection<T>)(object)db.ReportSchedules;
        }

        if (typeof(T) == typeof(Dashlet))
        {
            return (IMongoCollection<T>)(object)db.Dashlets;
        }

        if (typeof(T) == typeof(TenantKpiDefinition))
        {
            return (IMongoCollection<T>)(object)db.TenantKpiDefinitions;
        }

        throw new InvalidOperationException(
            $"No Mongo collection is mapped for {typeof(T).Name}.");
    }

    protected FilterDefinition<T> TenantFilter =>
        Builders<T>.Filter.Eq(e => e.TenantId, _tenant.TenantId);

    public virtual async Task<T?> GetByIdAsync(Guid id, CancellationToken ct = default)
    {
        var filter = Builders<T>.Filter.And(
            Builders<T>.Filter.Eq(IdElementName, id),
            TenantFilter);
        return await Collection.Find(filter).FirstOrDefaultAsync(ct);
    }

    public async Task<bool> ExistsAsync(Expression<Func<T, bool>> predicate, CancellationToken ct = default)
    {
        var filter = Builders<T>.Filter.And(
            TenantFilter,
            Builders<T>.Filter.Where(predicate));
        return await Collection.Find(filter).AnyAsync(ct);
    }

    public async Task<PagedResult<T>> ListAsync(Expression<Func<T, bool>>? predicate, PaginationParams paging,
        CancellationToken ct = default)
    {
        var filter = predicate is null
            ? TenantFilter
            : Builders<T>.Filter.And(TenantFilter, Builders<T>.Filter.Where(predicate));
        var total = await Collection.CountDocumentsAsync(filter, cancellationToken: ct);
        var items = await Collection.Find(filter)
            .Sort(Builders<T>.Sort
                .Ascending(e => e.CreatedAt)
                .Ascending(IdElementName))
            .Skip((paging.NormalizedPage - 1) * paging.NormalizedPageSize)
            .Limit(paging.NormalizedPageSize)
            .ToListAsync(ct);
        return new PagedResult<T>(items, paging.NormalizedPage, paging.NormalizedPageSize, total);
    }

    public void Add(T entity)
    {
        var now = DateTimeOffset.UtcNow;
        if (entity.TenantId == Guid.Empty)
        {
            entity.TenantId = _tenant.TenantId;
        }

        entity.CreatedAt = now;
        entity.UpdatedAt = now;
        entity.Version = 1;
        Collection.InsertOne(entity);
    }

    public void Update(T entity)
    {
        entity.UpdatedAt = DateTimeOffset.UtcNow;
        entity.Version++;
        var filter = Builders<T>.Filter.And(
            Builders<T>.Filter.Eq(IdElementName, GetId(entity)),
            TenantFilter);
        Collection.ReplaceOne(filter, entity);
    }

    public void Remove(T entity)
    {
        var filter = Builders<T>.Filter.And(
            Builders<T>.Filter.Eq(IdElementName, GetId(entity)),
            TenantFilter);
        Collection.DeleteOne(filter);
    }

    private static Guid GetId(T entity) =>
        (Guid)BsonClassMap.LookupClassMap(typeof(T)).GetMemberMap("Id").Getter(entity)!;
}
