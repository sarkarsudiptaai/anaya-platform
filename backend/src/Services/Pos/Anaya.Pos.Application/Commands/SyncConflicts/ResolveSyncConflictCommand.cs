using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using Anaya.Pos.Application.Cqrs;
using Anaya.Pos.Application.Repositories;
using Anaya.Pos.Domain;
using FluentValidation;
using MediatR;

namespace Anaya.Pos.Application.Commands.SyncConflicts;

/// <summary>
/// Resolves an OPEN conflict AND executes the effect (Slice 5, S-E4.3) -
/// resolution is no longer free text that changes nothing:
/// ACCEPT_CHARGED_PRICE (price/tax variance: the charged price stands,
/// recorded), ACCEPT_AS_LATE (late sale stays on its business date),
/// REPOST_TO_SESSION (late sale attaches to a named OPEN session),
/// REVERSE_SALE (void + PosSaleVoided, approver step-up, stock comes
/// back through the void leg), ACKNOWLEDGE (oversell/unknown/sequence:
/// human decision recorded; the stock leg remains Inventory's).
/// The executed action + timestamp are stored on the conflict and both
/// actors are audited.
/// </summary>
public sealed record ResolveSyncConflictCommand(Guid ConflictId,
    ResolveSyncConflictRequest Request, PosActor? Actor = null,
    PosActor? Approver = null)
    : ICommand<SyncConflictResponse>;

public sealed class ResolveSyncConflictCommandValidator
    : AbstractValidator<ResolveSyncConflictCommand>
{
    public ResolveSyncConflictCommandValidator()
    {
        RuleFor(x => x.ConflictId).NotEmpty();
        RuleFor(x => x.Request.Resolution).NotEmpty().MaximumLength(500);
        RuleFor(x => x.Request.Action).MaximumLength(64)
            .When(x => x.Request.Action is not null);
    }
}

public sealed class ResolveSyncConflictCommandHandler
    : IRequestHandler<ResolveSyncConflictCommand, Result<SyncConflictResponse>>
{
    private readonly ISyncConflictRepository _conflicts;
    private readonly IUnitOfWork _uow;
    private readonly IPosAuditLogRepository? _audit;
    private readonly ISaleRepository? _sales;
    private readonly ISaleLineRepository? _lines;
    private readonly IVoidRepository? _voids;
    private readonly IDaySessionRepository? _sessions;
    private readonly IOutboxWriter? _outbox;
    private readonly ITenantProvider? _tenant;
    private readonly TimeProvider _clock;

    public ResolveSyncConflictCommandHandler(ISyncConflictRepository conflicts,
        IUnitOfWork uow, IPosAuditLogRepository? audit = null,
        ISaleRepository? sales = null, ISaleLineRepository? lines = null,
        IVoidRepository? voids = null, IDaySessionRepository? sessions = null,
        IOutboxWriter? outbox = null, ITenantProvider? tenant = null,
        TimeProvider? clock = null)
    {
        _conflicts = conflicts; _uow = uow; _audit = audit; _sales = sales;
        _lines = lines; _voids = voids; _sessions = sessions;
        _outbox = outbox; _tenant = tenant;
        _clock = clock ?? TimeProvider.System;
    }

    public async Task<Result<SyncConflictResponse>> Handle(
        ResolveSyncConflictCommand cmd, CancellationToken ct)
    {
        var actorResult = PosActor.Require(cmd.Actor);
        if (actorResult.IsFailure)
            return Result<SyncConflictResponse>.Failure(actorResult.Error!);
        var actor = actorResult.Value!;

        var conflict = await _conflicts.GetByIdAsync(cmd.ConflictId, ct);
        if (conflict is null)
            return Result<SyncConflictResponse>.Failure(Errors.NotFound("SyncConflict"));
        if (conflict.Status != SyncConflict.Open)
            return Result<SyncConflictResponse>.Failure(Errors.Validation(
                $"Only an OPEN conflict can be resolved (current status: {conflict.Status})."));

        var action = string.IsNullOrWhiteSpace(cmd.Request.Action)
            ? DefaultAction(conflict.ConflictType)
            : cmd.Request.Action.Trim().ToUpperInvariant();
        var now = _clock.GetUtcNow();
        PosActor? approver = null;
        Sale? sale = null;
        if (_sales is not null && conflict.DocumentType == "SALE")
            sale = await _sales.GetByIdAsync(conflict.DocumentId, ct);

        switch (action)
        {
            case SyncConflict.AcceptChargedPrice:
            case SyncConflict.AcceptAsLate:
            case SyncConflict.Acknowledge:
                break;
            case SyncConflict.RepostToSession:
            {
                if (sale is null || _sessions is null)
                    return Fail("Repost needs the ingested sale and a target session.");
                if (cmd.Request.TargetDaySessionId is not { } targetId)
                    return Fail("REPOST_TO_SESSION needs TargetDaySessionId.");
                var session = await _sessions.GetByIdAsync(targetId, ct);
                if (session is null || session.Status != DaySession.Open
                    || session.StoreId != sale.StoreId
                    || session.TillId != sale.TillId)
                    return Fail("Target session must be OPEN for this sale's store/till.");
                var scope = actor.RequireStore(sale.StoreId);
                if (scope.IsFailure)
                    return Result<SyncConflictResponse>.Failure(scope.Error!);
                var attached = sale.AttachToSession(session.Id);
                if (attached.IsFailure)
                    return Result<SyncConflictResponse>.Failure(attached.Error!);
                break;
            }
            case SyncConflict.ReverseSale:
            {
                if (sale is null || _voids is null || _lines is null
                    || _outbox is null || _tenant is null)
                    return Fail("Reverse needs the ingested sale on this service.");
                if (sale.Status != Sale.Completed)
                    return Fail($"Only a COMPLETED sale can be reversed (current: {sale.Status}).");
                var scope = actor.RequireStore(sale.StoreId);
                if (scope.IsFailure)
                    return Result<SyncConflictResponse>.Failure(scope.Error!);
                var approverResult = PosActor.RequireApprover(actor, cmd.Approver,
                    "pos.void.approve", sale.StoreId);
                if (approverResult.IsFailure)
                    return Result<SyncConflictResponse>.Failure(approverResult.Error!);
                approver = approverResult.Value!;
                var voidRecord = Domain.Void.Create(sale.Id, "SYNC_CONFLICT_REVERSAL",
                    actor.UserId, approver.UserId);
                if (voidRecord.IsFailure)
                    return Result<SyncConflictResponse>.Failure(voidRecord.Error!);
                var voided = sale.Void();
                if (voided.IsFailure)
                    return Result<SyncConflictResponse>.Failure(voided.Error!);
                _voids.Add(voidRecord.Value!);
                var lines = new List<SaleLine>();
                for (var page = 1; ; page++)
                {
                    var batch = await _lines.ListAsync(l => l.SaleId == sale.Id,
                        new PaginationParams(page, 100), ct);
                    lines.AddRange(batch.Items);
                    if (batch.Items.Count < 100) break;
                }
                await _outbox.AddAsync("Sale", sale.Id, nameof(PosSaleVoided),
                    new PosSaleVoided(_tenant.TenantId, sale.Id, sale.InvoiceNumber,
                        sale.StoreId, sale.GrandTotal,
                        lines.Select(l => new PosSaleLineItem(l.SkuId, l.Qty,
                            l.BatchId, l.LineTotal)).ToList(), now,
                        sale.CustomerId), ct);
                break;
            }
            default:
                return Fail($"Unknown resolution action '{action}'. Use " +
                    "ACCEPT_CHARGED_PRICE, ACCEPT_AS_LATE, REPOST_TO_SESSION, " +
                    "REVERSE_SALE or ACKNOWLEDGE.");
        }

        var resolved = conflict.ResolveWithExecution(actor.UserId,
            cmd.Request.Resolution, action, now);
        if (resolved.IsFailure)
            return Result<SyncConflictResponse>.Failure(resolved.Error!);

        _audit?.Add(PosAuditLog.Create(sale?.StoreId, sale?.TillId, actor.UserId,
            approver?.UserId, PosAuditLog.SyncConflictResolved, "SyncConflict",
            conflict.Id, cmd.Request.Resolution,
            $"type={conflict.ConflictType} action={action} " +
            $"document={conflict.DocumentType}:{conflict.DocumentId}").Value!);
        await _uow.SaveChangesAsync(ct);
        return Result<SyncConflictResponse>.Success(
            SyncConflictResponse.From(conflict));

        Result<SyncConflictResponse> Fail(string message) =>
            Result<SyncConflictResponse>.Failure(Errors.Validation(message));
    }

    private static string DefaultAction(string conflictType) => conflictType switch
    {
        SyncConflict.PriceVariance or SyncConflict.TaxVariance =>
            SyncConflict.AcceptChargedPrice,
        SyncConflict.LateClosedDay or SyncConflict.ClockSkew =>
            SyncConflict.AcceptAsLate,
        _ => SyncConflict.Acknowledge,
    };
}
