using Anaya.Exceptions.Domain;
using Anaya.Shared.Kernel;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Exceptions.Application;

/// <summary>
/// The slice of the Exceptions DbContext the application services need.
/// Defined here (not in Infrastructure) so Application never references Infrastructure:
/// the concrete <c>ExceptionsDbContext</c> implements this interface, and an
/// Application -&gt; Infrastructure project reference would be circular.
/// </summary>
public interface IExceptionsDbContext
{
    DbSet<AnomalyEvent> AnomalyEvents { get; }
    DbSet<ExceptionCase> ExceptionCases { get; }
    DbSet<CaseNote> CaseNotes { get; }
    DbSet<AiRecommendation> AiRecommendations { get; }
    DbSet<AiApproval> AiApprovals { get; }
    DbSet<AuditEvent> AuditEvents { get; }
    DbSet<DetectionRule> DetectionRules { get; }
    DbSet<RecommendationExecution> RecommendationExecutions { get; }
    DbSet<AuditChainEntry> AuditChainEntries { get; }
    DbSet<OutboxEvent> OutboxEvents { get; }
    DbSet<InboxEvent> InboxEvents { get; }

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}
