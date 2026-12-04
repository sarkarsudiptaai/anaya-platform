using Anaya.Finance.Domain;
using Anaya.Shared.Kernel;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Finance.Application;

/// <summary>
/// The slice of the Finance DbContext the application services need.
/// Defined here (not in Infrastructure) so Application never references Infrastructure:
/// the concrete <c>FinanceDbContext</c> implements this interface, and an
/// Application -&gt; Infrastructure project reference would be circular.
/// </summary>
public interface IFinanceDbContext
{
    DbSet<GlAccount> GlAccounts { get; }
    DbSet<JournalEntry> JournalEntries { get; }
    DbSet<JournalLine> JournalLines { get; }
    DbSet<Payable> Payables { get; }
    DbSet<Receivable> Receivables { get; }
    DbSet<Payment> Payments { get; }
    DbSet<Settlement> Settlements { get; }
    DbSet<BankAccount> BankAccounts { get; }
    DbSet<Budget> Budgets { get; }
    DbSet<OutboxEvent> OutboxEvents { get; }
    DbSet<InboxEvent> InboxEvents { get; }

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}
