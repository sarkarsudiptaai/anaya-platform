namespace Anaya.Reporting.Application.Repositories;

/// <summary>
/// Unit of work. For Mongo there is no DbContext to save: Infrastructure
/// implements this over the driver session — a transaction commit where
/// the driver supports it, a no-op otherwise (each repository call is
/// already its own write). Handlers still call it once at the end, the
/// same shape as every other service, so the outbox row and the change
/// stay in one unit of work wherever the store allows it.
/// </summary>
public interface IUnitOfWork
{
    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}
