using Anaya.Exceptions.Application.Repositories;
using Anaya.Exceptions.Domain;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;

namespace Anaya.Exceptions.Application.Consumers;

/// <summary>
/// Slice 5 (S-E4.3): POS offline-ingestion conflicts open a human-owned
/// exception case here — oversell, blocked SKU sold, price/tax variance,
/// late closed day and friends are never silent. This is Exceptions'
/// first consumer; it invents no detection rule (POS already typed the
/// conflict), it only records the case. Idempotent via inbox_events and
/// the deterministic case number; redelivery is a no-op. Resolving the
/// case here does not resolve the POS conflict — the executed resolution
/// lives in POS (accept/repost/reverse); this case is the work queue.
/// </summary>
public sealed class PosSyncConflictHandler
{
    private readonly IInboxStore _inbox;
    private readonly IExceptionCaseRepository _cases;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public PosSyncConflictHandler(IInboxStore inbox,
        IExceptionCaseRepository cases, IUnitOfWork uow,
        IOutboxWriter outbox, ITenantProvider tenant)
    {
        _inbox = inbox; _cases = cases; _uow = uow;
        _outbox = outbox; _tenant = tenant;
    }

    public async Task<Result> HandleAsync(PosSyncConflictRaised evt,
        CancellationToken ct = default)
    {
        var eventId = $"PosSyncConflictRaised:{evt.ConflictId}";
        if (!await _inbox.TryRecordAsync(eventId, evt.TenantId, ct))
            return Result.Success(); // redelivery

        var caseNumber = $"POS-SYNC-{evt.ConflictId:N}"[..24];
        if (await _cases.ExistsAsync(c => c.CaseNumber == caseNumber, ct))
        {
            await _uow.SaveChangesAsync(ct);
            return Result.Success();
        }

        var type = string.IsNullOrWhiteSpace(evt.ConflictType)
            ? "SYNC_CONFLICT" : evt.ConflictType;
        var title = $"POS offline {type.ToLowerInvariant().Replace('_', ' ')}" +
            (string.IsNullOrWhiteSpace(evt.Detail) ? string.Empty
                : $": {evt.Detail}");
        if (title.Length > 256) title = title[..256];

        var created = ExceptionCase.Create(caseNumber, "POS_SYNC_CONFLICT",
            evt.ConflictId, title, null);
        if (created.IsFailure) return Result.Failure(created.Error!);
        var exceptionCase = created.Value!;
        _cases.Add(exceptionCase);
        await _outbox.AddAsync("ExceptionCase", exceptionCase.Id,
            nameof(ExceptionCaseOpened),
            new ExceptionCaseOpened(_tenant.TenantId, exceptionCase.Id,
                exceptionCase.CaseNumber, exceptionCase.SourceType,
                exceptionCase.SourceId, DateTimeOffset.UtcNow), ct);
        await _uow.SaveChangesAsync(ct);
        return Result.Success();
    }
}
