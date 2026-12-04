namespace Anaya.Reporting.Application;

/// <summary>
/// The slice of the Reporting data store the application services need.
/// Reporting is MongoDB (REPORTING_DESIGN_SPEC.md §5), so there is no
/// DbContext and no DbSet&lt;T&gt;: data access goes through the repository
/// interfaces only, and this slice exists for parity with the other
/// services and for the unit-of-work commit. Infrastructure implements
/// <see cref="SaveChangesAsync"/> over the Mongo driver: where the driver
/// supports multi-document transactions it commits the session's writes;
/// otherwise it is a no-op, because each repository call is already its
/// own write (see the spec §5 — the consumer's inbox row is written
/// first, so a failed value write is retried cleanly by redelivery).
/// </summary>
public interface IReportingDbContext
{
    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}
