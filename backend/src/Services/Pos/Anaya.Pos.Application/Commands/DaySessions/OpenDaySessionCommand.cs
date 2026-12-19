using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using Anaya.Pos.Application.Cqrs;
using Anaya.Pos.Application.Repositories;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Pos.Application.Commands.DaySessions;

/// <summary>
/// Opens a till day (Slice 3: S-E2.1 actor from JWT, S-E2.11 store scope,
/// S-E5.1 business date). OpenedBy is the authenticated actor, never the
/// body. One OPEN session per till (handler check + DB partial-unique index).
/// A second session for the same till + business date after a close is a
/// supervised re-open: reason + manager approver (pos.day.reopen) required,
/// recorded on the session and in the audit log. An OPEN session from an
/// earlier business date is stale: it must be closed (force-close with
/// override if needed) before a new day opens — the escalation path.
/// Emits <c>PosDaySessionOpened</c>.
/// </summary>
public sealed record OpenDaySessionCommand(OpenDaySessionRequest Request,
    PosActor? Actor = null, PosActor? Approver = null)
    : ICommand<DaySessionResponse>;

public sealed class OpenDaySessionCommandValidator : AbstractValidator<OpenDaySessionCommand>
{
    public OpenDaySessionCommandValidator()
    {
        RuleFor(x => x.Request.StoreId).NotEmpty();
        RuleFor(x => x.Request.TillId).NotEmpty();
        RuleFor(x => x.Request.OpeningCash).GreaterThanOrEqualTo(0);
        RuleFor(x => x.Request.ReopenReason).MaximumLength(500);
    }
}

public sealed class OpenDaySessionCommandHandler
    : IRequestHandler<OpenDaySessionCommand, Result<DaySessionResponse>>
{
    private readonly IDaySessionRepository _sessions;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;
    private readonly IPosAuditLogRepository? _audit;
    private readonly IDeviceRepository? _devices;
    private readonly TimeProvider _clock;
    private readonly BusinessDayOptions _businessDay;

    public OpenDaySessionCommandHandler(IDaySessionRepository sessions, IUnitOfWork uow,
        IOutboxWriter outbox, ITenantProvider tenant,
        IPosAuditLogRepository? audit = null, TimeProvider? clock = null,
        BusinessDayOptions? businessDay = null, IDeviceRepository? devices = null)
    {
        _sessions = sessions;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
        _audit = audit;
        _clock = clock ?? TimeProvider.System;
        _businessDay = businessDay ?? new BusinessDayOptions();
        _devices = devices;
    }

    public async Task<Result<DaySessionResponse>> Handle(OpenDaySessionCommand cmd,
        CancellationToken ct)
    {
        var actorResult = PosActor.Require(cmd.Actor);
        if (actorResult.IsFailure)
        {
            return Result<DaySessionResponse>.Failure(actorResult.Error!);
        }

        var actor = actorResult.Value!;
        var request = cmd.Request;
        var scope = actor.RequireStore(request.StoreId);
        if (scope.IsFailure)
        {
            return Result<DaySessionResponse>.Failure(scope.Error!);
        }

        // S-E3.1: only an enrolled ACTIVE till device bound to this
        // store+till may open the day; invented/revoked tills are blocked.
        var deviceGuard = await DeviceGuard.RequireActiveTillAsync(
            _devices, request.StoreId, request.TillId, ct);
        if (deviceGuard.IsFailure)
        {
            return Result<DaySessionResponse>.Failure(deviceGuard.Error!);
        }

        var businessDate = _businessDay.BusinessDate(_clock.GetUtcNow());

        var open = await _sessions.ListAsync(s => s.TillId == request.TillId
            && s.Status == Domain.DaySession.Open, new PaginationParams(1, 1), ct);
        if (open.Total > 0)
        {
            var existing = open.Items[0];
            var stale = existing.BusinessDate < businessDate
                ? $" It is stale (business date {existing.BusinessDate:yyyy-MM-dd}); close or force-close it first."
                : " Close it before opening another.";
            return Result<DaySessionResponse>.Failure(Errors.Conflict(
                "Till already has an OPEN day session." + stale));
        }

        // Supervised re-open: a CLOSED session already exists for this
        // till + business date.
        var closedToday = await _sessions.ListAsync(s => s.TillId == request.TillId
            && s.BusinessDate == businessDate && s.Status == Domain.DaySession.Closed,
            new PaginationParams(1, 1), ct);
        Domain.DaySession? reopenOf = closedToday.Total > 0 ? closedToday.Items[0] : null;
        PosActor? approver = null;
        if (reopenOf is not null)
        {
            if (string.IsNullOrWhiteSpace(request.ReopenReason))
            {
                return Result<DaySessionResponse>.Failure(Errors.Conflict(
                    "This till already closed for today. Re-opening needs a reason and a manager approval (pos.day.reopen)."));
            }

            var approverResult = PosActor.RequireApprover(actor, cmd.Approver,
                "pos.day.reopen", request.StoreId);
            if (approverResult.IsFailure)
            {
                return Result<DaySessionResponse>.Failure(approverResult.Error!);
            }

            approver = approverResult.Value!;
        }

        var created = Domain.DaySession.Create(request.StoreId, request.TillId,
            actor.UserId, request.OpeningCash, businessDate);
        if (created.IsFailure)
        {
            return Result<DaySessionResponse>.Failure(created.Error!);
        }

        var session = created.Value!;
        if (reopenOf is not null)
        {
            session.MarkReopenOf(reopenOf.Id, request.ReopenReason!, approver!.UserId);
        }

        _sessions.Add(session);
        _audit?.Add(Domain.PosAuditLog.Create(session.StoreId, session.TillId, actor.UserId,
            approver?.UserId,
            reopenOf is null ? Domain.PosAuditLog.DayOpened : Domain.PosAuditLog.DayReopened,
            "DaySession", session.Id, request.ReopenReason,
            $"businessDate={businessDate:yyyy-MM-dd}").Value!);

        await _outbox.AddAsync("DaySession", session.Id, nameof(PosDaySessionOpened),
            new PosDaySessionOpened(_tenant.TenantId, session.Id, session.StoreId,
                session.TillId, session.OpeningCash, DateTimeOffset.UtcNow), ct);

        try
        {
            await _uow.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (PostgresExceptionHelper.IsUniqueViolation(ex))
        {
            return Result<DaySessionResponse>.Failure(Errors.Conflict(
                "Day session could not be opened: a conflicting session already exists."));
        }

        return Result<DaySessionResponse>.Success(DaySessionResponse.From(session));
    }
}
