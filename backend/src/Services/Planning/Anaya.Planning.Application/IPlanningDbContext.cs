using Anaya.Planning.Domain;
using Anaya.Shared.Kernel;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Planning.Application;

/// <summary>
/// The slice of the Planning DbContext the application services need.
/// Defined here (not in Infrastructure) so Application never references Infrastructure:
/// the concrete <c>PlanningDbContext</c> implements this interface, and an
/// Application -&gt; Infrastructure project reference would be circular.
/// </summary>
public interface IPlanningDbContext
{
    DbSet<Plan> Plans { get; }
    DbSet<Forecast> Forecasts { get; }
    DbSet<ForecastEvaluation> ForecastEvaluations { get; }
    DbSet<ReplenishmentSuggestion> ReplenishmentSuggestions { get; }
    DbSet<OtbBudget> OtbBudgets { get; }
    DbSet<Assortment> Assortments { get; }
    DbSet<DemandActual> DemandActuals { get; }
    DbSet<ForecastRun> ForecastRuns { get; }
    DbSet<PlanningCalendarPeriod> PlanningCalendarPeriods { get; }
    DbSet<OtbCommitment> OtbCommitments { get; }
    DbSet<OutboxEvent> OutboxEvents { get; }
    DbSet<InboxEvent> InboxEvents { get; }

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}
