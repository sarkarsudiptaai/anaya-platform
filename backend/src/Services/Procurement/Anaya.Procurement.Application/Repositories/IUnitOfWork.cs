namespace Anaya.Procurement.Application.Repositories;

/// <summary>
/// The unit of work is the DbContext: one method, implemented by the DbContext
/// itself (registered as <c>AddScoped&lt;IUnitOfWork&gt;(sp =&gt;
/// sp.GetRequiredService&lt;ProcurementDbContext&gt;())</c> in the Api, the same trick
/// Procurement already uses for <c>IProcurementDbContext</c>).
/// </summary>
public interface IUnitOfWork
{
    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}
