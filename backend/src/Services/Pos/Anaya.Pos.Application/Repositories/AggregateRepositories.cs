using Anaya.Pos.Domain;

namespace Anaya.Pos.Application.Repositories;

public interface IDaySessionRepository : IRepository<DaySession>
{
}

public interface ISaleRepository : IRepository<Sale>
{
    /// <summary>Expected cash for a day session as one aggregate query
    /// (S-E2.12): opening cash + per-COMPLETED-sale cash (AUTHORISED/CAPTURED)
    /// capped at the sale grand total. No page-and-sum.</summary>
    Task<decimal> GetExpectedCashAsync(DaySession session, CancellationToken ct = default);

    /// <summary>Count of DRAFT sales in a session (close guard, S-E5.2).</summary>
    Task<int> CountDraftsAsync(Guid daySessionId, CancellationToken ct = default);
}

public interface ISaleLineRepository : IRepository<SaleLine>
{
}

public interface ISalePaymentRepository : IRepository<SalePayment>
{
    /// <summary>Sum of payments counting toward the total (AUTHORISED/CAPTURED)
    /// as one aggregate query — a sale with &gt;100 payments completes correctly
    /// (S-E2.12).</summary>
    Task<decimal> SumCountingTowardTotalAsync(Guid saleId, CancellationToken ct = default);
}

public interface IVoidRepository : IRepository<Domain.Void>
{
}

public interface IOfflineSyncQueueRepository : IRepository<OfflineSyncQueue>
{
    /// <summary>Unsynced (QUEUED/FAILED/CONFLICT) queue entries for documents
    /// belonging to a day session's sales (close guard, S-E5.2).</summary>
    Task<int> CountUnsyncedForSessionAsync(Guid daySessionId, CancellationToken ct = default);
}

public interface ISyncConflictRepository : IRepository<SyncConflict>
{
    Task<int> CountOpenForSessionAsync(Guid daySessionId, CancellationToken ct = default);
}

/// <summary>Append-only audit log (S-E2.2): Add + read only, no update/delete.</summary>
public interface IPosAuditLogRepository : IRepository<PosAuditLog>
{
}
