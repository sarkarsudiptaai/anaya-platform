using System.Text.Json;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using Anaya.Pos.Application.Cqrs;
using Anaya.Pos.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Pos.Application.Commands.DaySessions;

/// <summary>
/// Closes an OPEN day session with counted cash (Slice 3: S-E2.1 actor,
/// S-E2.11 store scope, S-E2.12 aggregate expected cash, S-E5.2 guards).
/// ExpectedCash is computed by aggregate query, not typed and not
/// page-and-summed. Close is blocked while DRAFT sales, unsynced offline
/// documents or OPEN sync conflicts exist for the session, unless a manager
/// overrides (pos.day.close.override, reason recorded, both actors audited)
/// — that override is also the force-close path for a stale session.
/// Emits <c>PosDaySessionClosed</c>.
/// </summary>
public sealed record CloseDaySessionCommand(Guid DaySessionId, CloseDaySessionRequest Request,
    PosActor? Actor = null, PosActor? Approver = null)
    : ICommand<DaySessionResponse>;

public sealed class CloseDaySessionCommandValidator : AbstractValidator<CloseDaySessionCommand>
{
    public CloseDaySessionCommandValidator()
    {
        RuleFor(x => x.DaySessionId).NotEmpty();
        RuleFor(x => x.Request.ClosingCash).GreaterThanOrEqualTo(0);
        RuleFor(x => x.Request.ForceCloseReason).MaximumLength(500);
    }
}

public sealed class CloseDaySessionCommandHandler
    : IRequestHandler<CloseDaySessionCommand, Result<DaySessionResponse>>
{
    private readonly IDaySessionRepository _sessions;
    private readonly ISaleRepository _sales;
    private readonly ISalePaymentRepository _payments;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;
    private readonly IOfflineSyncQueueRepository? _queue;
    private readonly ISyncConflictRepository? _conflicts;
    private readonly IPosAuditLogRepository? _audit;
    private readonly IOfflineIngestionRepository? _ingestions;
    private readonly ICashMovementRepository? _movements;
    private readonly IDayCloseReportRepository? _reports;
    private readonly ISaleLineRepository? _lines;
    private readonly MoneyAuthorityOptions _options;

    public CloseDaySessionCommandHandler(IDaySessionRepository sessions, ISaleRepository sales,
        ISalePaymentRepository payments, IUnitOfWork uow, IOutboxWriter outbox,
        ITenantProvider tenant, IOfflineSyncQueueRepository? queue = null,
        ISyncConflictRepository? conflicts = null, IPosAuditLogRepository? audit = null,
        IOfflineIngestionRepository? ingestions = null,
        ICashMovementRepository? movements = null,
        IDayCloseReportRepository? reports = null,
        ISaleLineRepository? lines = null,
        MoneyAuthorityOptions? options = null)
    {
        _sessions = sessions;
        _sales = sales;
        _payments = payments;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
        _queue = queue;
        _conflicts = conflicts;
        _audit = audit;
        _ingestions = ingestions;
        _movements = movements;
        _reports = reports;
        _lines = lines;
        _options = options ?? new MoneyAuthorityOptions();
    }

    public async Task<Result<DaySessionResponse>> Handle(CloseDaySessionCommand cmd,
        CancellationToken ct)
    {
        var actorResult = PosActor.Require(cmd.Actor);
        if (actorResult.IsFailure)
        {
            return Result<DaySessionResponse>.Failure(actorResult.Error!);
        }

        var actor = actorResult.Value!;
        var session = await _sessions.GetByIdAsync(cmd.DaySessionId, ct);
        if (session is null)
        {
            return Result<DaySessionResponse>.Failure(Errors.NotFound("DaySession"));
        }

        var scope = actor.RequireStore(session.StoreId);
        if (scope.IsFailure)
        {
            return Result<DaySessionResponse>.Failure(scope.Error!);
        }

        if (session.Status != Domain.DaySession.Open)
        {
            return Result<DaySessionResponse>.Failure(Errors.Validation(
                $"Only an OPEN day session can be closed (current status: {session.Status})."));
        }

        var blockers = await CountBlockersAsync(session.Id, ct);
        PosActor? approver = null;
        if (blockers.Total > 0)
        {
            if (string.IsNullOrWhiteSpace(cmd.Request.ForceCloseReason))
            {
                return Result<DaySessionResponse>.Failure(Errors.Conflict(
                    $"Day cannot close: {blockers.Describe()}. Finish them, or force-close with a reason and manager approval."));
            }

            var approverResult = PosActor.RequireApprover(actor, cmd.Approver,
                "pos.day.close.override", session.StoreId);
            if (approverResult.IsFailure)
            {
                return Result<DaySessionResponse>.Failure(approverResult.Error!);
            }

            approver = approverResult.Value!;
        }

        // Blind count verification (S-E5.6): denominations, when given,
        // must sum to the declared closing cash.
        if (!string.IsNullOrWhiteSpace(cmd.Request.Denominations))
        {
            var counted = DenominationCounter.Sum(cmd.Request.Denominations);
            if (counted is null)
                return Result<DaySessionResponse>.Failure(Errors.Validation(
                    "Denominations must be a JSON map of denomination to count."));
            if (counted.Value != cmd.Request.ClosingCash)
                return Result<DaySessionResponse>.Failure(Errors.Validation(
                    $"Denomination count sums to {counted.Value}, not the " +
                    $"declared closing cash {cmd.Request.ClosingCash}. Recount."));
        }

        // Expected cash (S-E5.6): opening + capped cash sales + drawer
        // movements (paid-in/out, petty, supplier, drops/pickups, cash
        // refunds, void cash-back). Refund/payout days no longer show a
        // false shortage.
        var expectedCash = await _sales.GetExpectedCashAsync(session, ct);
        var movementRows = new List<Domain.CashMovement>();
        if (_movements is not null)
        {
            var page = 1;
            while (true)
            {
                var batch = await _movements.ListAsync(
                    m => m.DaySessionId == session.Id,
                    new PaginationParams(page, 100), ct);
                movementRows.AddRange(batch.Items);
                if (batch.Items.Count < 100) break;
                page++;
            }
            expectedCash += movementRows.Sum(m => m.SignedAmount);
        }

        // Variance governance: beyond threshold, reason + manager sign-off.
        var variance = cmd.Request.ClosingCash - expectedCash;
        PosActor? varianceApprover = null;
        if (Math.Abs(variance) > _options.VarianceApprovalThreshold)
        {
            if (string.IsNullOrWhiteSpace(cmd.Request.VarianceReason))
                return Result<DaySessionResponse>.Failure(Errors.Validation(
                    $"Cash variance {variance:0.00} exceeds the " +
                    $"{_options.VarianceApprovalThreshold:0.00} threshold — " +
                    "a variance reason and manager sign-off are required."));
            var approverResult = PosActor.RequireApprover(actor, cmd.Approver,
                "pos.day.close.override", session.StoreId);
            if (approverResult.IsFailure)
                return Result<DaySessionResponse>.Failure(approverResult.Error!);
            varianceApprover = approverResult.Value!;
        }

        var closed = session.Close(cmd.Request.ClosingCash, expectedCash, actor.UserId,
            approver is null ? null : cmd.Request.ForceCloseReason, approver?.UserId);
        if (closed.IsFailure)
        {
            return Result<DaySessionResponse>.Failure(closed.Error!);
        }

        // Immutable Z snapshot (S-E5.7), sequential per till.
        long? zNumber = null;
        if (_reports is not null)
        {
            var prior = await _reports.ListAsync(
                r => r.TillId == session.TillId, new PaginationParams(1, 1), ct);
            // Max Z via full scan page loop (till reports are one per day).
            long maxZ = 0;
            var page = 1;
            while (true)
            {
                var batch = await _reports.ListAsync(
                    r => r.TillId == session.TillId,
                    new PaginationParams(page, 100), ct);
                if (batch.Items.Count > 0)
                    maxZ = Math.Max(maxZ, batch.Items.Max(r => r.ZNumber));
                if (batch.Items.Count < 100) break;
                page++;
            }
            _ = prior;
            zNumber = maxZ + 1;
            var snapshot = await DayReportBuilder.BuildAsync(_sales, _lines,
                _payments, movementRows, session, expectedCash,
                cmd.Request.ClosingCash, ct);
            _reports.Add(Domain.DayCloseReport.Create(session.Id,
                session.StoreId, session.TillId, session.BusinessDate,
                zNumber.Value, snapshot, expectedCash,
                cmd.Request.ClosingCash, actor.UserId));
        }
        session.StampBlindClose(cmd.Request.Denominations,
            cmd.Request.VarianceReason, varianceApprover?.UserId, zNumber);

        _audit?.Add(Domain.PosAuditLog.Create(session.StoreId, session.TillId, actor.UserId,
            approver?.UserId,
            approver is null ? Domain.PosAuditLog.DayClosed : Domain.PosAuditLog.DayCloseOverride,
            "DaySession", session.Id, cmd.Request.ForceCloseReason,
            $"closing={session.ClosingCash} expected={session.ExpectedCash} variance={session.Variance} blockers={blockers.Describe()}").Value!);

        await _outbox.AddAsync("DaySession", session.Id, nameof(PosDaySessionClosed),
            new PosDaySessionClosed(_tenant.TenantId, session.Id, session.StoreId,
                session.TillId, session.ClosingCash!.Value, session.ExpectedCash!.Value,
                session.Variance!.Value, DateTimeOffset.UtcNow), ct);

        await _uow.SaveChangesAsync(ct);
        return Result<DaySessionResponse>.Success(DaySessionResponse.From(session));
    }

    private async Task<Blockers> CountBlockersAsync(Guid sessionId, CancellationToken ct)
    {
        var drafts = await _sales.CountDraftsAsync(sessionId, ct);
        var unsynced = _queue is null ? 0 : await _queue.CountUnsyncedForSessionAsync(sessionId, ct);
        var conflicts = _conflicts is null ? 0 : await _conflicts.CountOpenForSessionAsync(sessionId, ct);
        var rejected = _ingestions is null ? 0
            : await _ingestions.CountRejectedForSessionAsync(sessionId, ct);
        return new Blockers(drafts, unsynced + rejected, conflicts);
    }

    private sealed record Blockers(int Drafts, int Unsynced, int Conflicts)
    {
        public int Total => Drafts + Unsynced + Conflicts;

        public string Describe() =>
            $"{Drafts} draft sale(s), {Unsynced} unsynced offline document(s), {Conflicts} open sync conflict(s)";
    }
}
