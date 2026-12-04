namespace Anaya.Catalog.Application.Repositories;

/// <summary>
/// The unit of work is the DbContext: one method, implemented by the DbContext
/// itself (registered as <c>AddScoped&lt;IUnitOfWork&gt;(sp =&gt;
/// sp.GetRequiredService&lt;CatalogDbContext&gt;())</c> in the Api, the same trick
/// Catalog already uses for <c>ICatalogDbContext</c>).
/// </summary>
public interface IUnitOfWork
{
    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}
