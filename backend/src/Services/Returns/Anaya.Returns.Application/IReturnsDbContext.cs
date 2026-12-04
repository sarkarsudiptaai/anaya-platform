using Anaya.Returns.Domain;
using Anaya.Shared.Kernel;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Returns.Application;

/// <summary>
/// The slice of the Returns DbContext the application services need.
/// Defined here (not in Infrastructure) so Application never references Infrastructure:
/// the concrete <c>ReturnsDbContext</c> implements this interface, and an
/// Application -&gt; Infrastructure project reference would be circular.
/// </summary>
public interface IReturnsDbContext
{
    DbSet<Return> Returns { get; }
    DbSet<ReturnLine> ReturnLines { get; }
    DbSet<Inspection> Inspections { get; }
    DbSet<Refund> Refunds { get; }
    DbSet<Exchange> Exchanges { get; }
    DbSet<OutboxEvent> OutboxEvents { get; }
    DbSet<InboxEvent> InboxEvents { get; }

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}
