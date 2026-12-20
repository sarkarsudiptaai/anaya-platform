using Anaya.Pos.Application.Cqrs;
using Anaya.Pos.Application.Repositories;
using Anaya.Pos.Domain;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Pos.Application.Commands.Lifecycle;

/// <summary>
/// Slice 6 POS lifecycle (S-E5.3 shift, S-E5.4 hold/recall, S-E5.5 drawer
/// ledger, S-E5.7 X/Z, S-E5.9 receipt, S-E5.10 no-sale drawer, S-E5.11
/// training via sale flag, S-E2.5 bill discount, S-E2.6 promotion,
/// S-E2.7 invoice gaps/blocks, S-E2.8 tender removal). Actor always from
/// JWT; approver is a second authenticated token where money moves.
/// </summary>

// ---------- Shift (S-E5.3) ----------

public sealed record OpenShiftCommand(OpenShiftRequest Request, PosActor? Actor = null)
    : ICommand<ShiftResponse>;

public sealed class OpenShiftCommandHandler
    : IRequestHandler<OpenShiftCommand, Result<ShiftResponse>>
{
    private readonly IShiftSessionRepository _shifts;
    private readonly IDaySessionRepository _sessions;
    private readonly IUnitOfWork _uow;
    private readonly IPosAuditLogRepository? _audit;

    public OpenShiftCommandHandler(IShiftSessionRepository shifts,
        IDaySessionRepository sessions, IUnitOfWork uow,
        IPosAuditLogRepository? audit = null)
    { _shifts = shifts; _sessions = sessions; _uow = uow; _audit = audit; }

    public async Task<Result<ShiftResponse>> Handle(OpenShiftCommand cmd,
        CancellationToken ct)
    {
        var actorResult = PosActor.Require(cmd.Actor);
        if (actorResult.IsFailure)
            return Result<ShiftResponse>.Failure(actorResult.Error!);
        var actor = actorResult.Value!;
        var session = await _sessions.GetByIdAsync(cmd.Request.DaySessionId, ct);
        if (session is null)
            return Result<ShiftResponse>.Failure(Errors.NotFound("DaySession"));
        if (session.Status != DaySession.Open)
            return Result<ShiftResponse>.Failure(Errors.Validation(
                "A shift needs an OPEN day session."));
        var scope = actor.RequireStore(session.StoreId);
        if (scope.IsFailure) return Result<ShiftResponse>.Failure(scope.Error!);
        var open = (await _shifts.ListAsync(
            sh => sh.TillId == session.TillId && sh.Status == ShiftSession.Open,
            new PaginationParams(1, 1), ct)).Items.FirstOrDefault();
        if (open is not null)
            return Result<ShiftResponse>.Failure(Errors.Conflict(
                open.CashierId == actor.UserId
                    ? "You already have an open shift on this till."
                    : "Another cashier's shift is open on this till — " +
                      "blind handover (sign-off) first."));
        var created = ShiftSession.Create(session.Id, session.StoreId,
            session.TillId, actor.UserId, cmd.Request.OpeningFloat);
        if (created.IsFailure)
            return Result<ShiftResponse>.Failure(created.Error!);
        _shifts.Add(created.Value!);
        _audit?.Add(PosAuditLog.Create(session.StoreId, session.TillId,
            actor.UserId, null, PosAuditLog.ShiftOpened, "ShiftSession",
            created.Value!.Id, null,
            $"float={cmd.Request.OpeningFloat}").Value!);
        await _uow.SaveChangesAsync(ct);
        return Result<ShiftResponse>.Success(ShiftResponse.From(created.Value!));
    }
}

public sealed record CloseShiftCommand(Guid ShiftId, CloseShiftRequest Request,
    PosActor? Actor = null) : ICommand<ShiftResponse>;

public sealed class CloseShiftCommandHandler
    : IRequestHandler<CloseShiftCommand, Result<ShiftResponse>>
{
    private readonly IShiftSessionRepository _shifts;
    private readonly ISaleRepository _sales;
    private readonly IUnitOfWork _uow;
    private readonly IPosAuditLogRepository? _audit;

    public CloseShiftCommandHandler(IShiftSessionRepository shifts,
        ISaleRepository sales, IUnitOfWork uow,
        IPosAuditLogRepository? audit = null)
    { _shifts = shifts; _sales = sales; _uow = uow; _audit = audit; }

    public async Task<Result<ShiftResponse>> Handle(CloseShiftCommand cmd,
        CancellationToken ct)
    {
        var actorResult = PosActor.Require(cmd.Actor);
        if (actorResult.IsFailure)
            return Result<ShiftResponse>.Failure(actorResult.Error!);
        var actor = actorResult.Value!;
        var shift = await _shifts.GetByIdAsync(cmd.ShiftId, ct);
        if (shift is null)
            return Result<ShiftResponse>.Failure(Errors.NotFound("ShiftSession"));
        if (shift.CashierId != actor.UserId && !actor.Has("pos.day.close.override"))
            return Result<ShiftResponse>.Failure(Errors.Forbidden(
                "Only the shift's cashier (or a manager) can sign it off."));
        var closed = shift.Close(actor.UserId, cmd.Request.HandoverCount,
            cmd.Request.Note);
        if (closed.IsFailure)
            return Result<ShiftResponse>.Failure(closed.Error!);
        var shiftSales = await DayReportBuilder.ListAllAsync(_sales,
            s => s.ShiftId == shift.Id && !s.IsTraining
                && s.Status != Sale.Draft && s.Status != Sale.Held, ct);
        _audit?.Add(PosAuditLog.Create(shift.StoreId, shift.TillId,
            actor.UserId, null, PosAuditLog.ShiftClosed, "ShiftSession",
            shift.Id, cmd.Request.Note,
            $"handover={cmd.Request.HandoverCount} sales={shiftSales.Count} " +
            $"total={shiftSales.Sum(s => s.GrandTotal)}").Value!);
        await _uow.SaveChangesAsync(ct);
        return Result<ShiftResponse>.Success(ShiftResponse.From(shift,
            shiftSales.Sum(s => s.GrandTotal), shiftSales.Count));
    }
}

// ---------- Hold / recall (S-E5.4) ----------

public sealed record HoldSaleCommand(Guid SaleId, HoldSaleRequest Request,
    PosActor? Actor = null) : ICommand<SaleResponse>;

public sealed class HoldSaleCommandHandler
    : IRequestHandler<HoldSaleCommand, Result<SaleResponse>>
{
    private readonly ISaleRepository _sales;
    private readonly IUnitOfWork _uow;
    private readonly IPosAuditLogRepository? _audit;
    private readonly MoneyAuthorityOptions _options;

    public HoldSaleCommandHandler(ISaleRepository sales, IUnitOfWork uow,
        IPosAuditLogRepository? audit = null, MoneyAuthorityOptions? options = null)
    { _sales = sales; _uow = uow; _audit = audit; _options = options ?? new(); }

    public async Task<Result<SaleResponse>> Handle(HoldSaleCommand cmd,
        CancellationToken ct)
    {
        var actorResult = PosActor.Require(cmd.Actor);
        if (actorResult.IsFailure)
            return Result<SaleResponse>.Failure(actorResult.Error!);
        var sale = await _sales.GetByIdAsync(cmd.SaleId, ct);
        if (sale is null)
            return Result<SaleResponse>.Failure(Errors.NotFound("Sale"));
        var scope = actorResult.Value!.RequireStore(sale.StoreId);
        if (scope.IsFailure) return Result<SaleResponse>.Failure(scope.Error!);
        var held = sale.Hold(cmd.Request.Reason, cmd.Request.RecallCode,
            actorResult.Value.UserId,
            DateTimeOffset.UtcNow.AddHours(_options.HoldExpiryHours));
        if (held.IsFailure) return Result<SaleResponse>.Failure(held.Error!);
        _audit?.Add(PosAuditLog.Create(sale.StoreId, sale.TillId,
            actorResult.Value.UserId, null, PosAuditLog.SaleHeld, "Sale",
            sale.Id, cmd.Request.Reason,
            $"recall={sale.RecallCode} value={sale.GrandTotal}").Value!);
        await _uow.SaveChangesAsync(ct);
        return Result<SaleResponse>.Success(SaleResponse.From(sale));
    }
}

public sealed record RecallSaleCommand(Guid SaleId, RecallSaleRequest Request,
    PosActor? Actor = null) : ICommand<SaleResponse>;

public sealed class RecallSaleCommandHandler
    : IRequestHandler<RecallSaleCommand, Result<SaleResponse>>
{
    private readonly ISaleRepository _sales;
    private readonly IDaySessionRepository _sessions;
    private readonly IUnitOfWork _uow;
    private readonly IPosAuditLogRepository? _audit;

    public RecallSaleCommandHandler(ISaleRepository sales,
        IDaySessionRepository sessions, IUnitOfWork uow,
        IPosAuditLogRepository? audit = null)
    { _sales = sales; _sessions = sessions; _uow = uow; _audit = audit; }

    public async Task<Result<SaleResponse>> Handle(RecallSaleCommand cmd,
        CancellationToken ct)
    {
        var actorResult = PosActor.Require(cmd.Actor);
        if (actorResult.IsFailure)
            return Result<SaleResponse>.Failure(actorResult.Error!);
        var sale = await _sales.GetByIdAsync(cmd.SaleId, ct);
        if (sale is null)
            return Result<SaleResponse>.Failure(Errors.NotFound("Sale"));
        var scope = actorResult.Value!.RequireStore(sale.StoreId);
        if (scope.IsFailure) return Result<SaleResponse>.Failure(scope.Error!);
        if (sale.Status == Sale.Held
            && !string.Equals(sale.RecallCode,
                cmd.Request.RecallCode.Trim(), StringComparison.OrdinalIgnoreCase))
            return Result<SaleResponse>.Failure(Errors.Forbidden(
                "Recall code does not match this held sale."));
        // Cross-till recall: target session must be OPEN at the same store.
        Guid? target = cmd.Request.TargetDaySessionId;
        if (target is { } targetId)
        {
            var session = await _sessions.GetByIdAsync(targetId, ct);
            if (session is null || session.Status != DaySession.Open
                || session.StoreId != sale.StoreId)
                return Result<SaleResponse>.Failure(Errors.Validation(
                    "Recall target must be an OPEN day session at this store."));
        }
        var recalled = sale.Recall(target);
        if (recalled.IsFailure)
            return Result<SaleResponse>.Failure(recalled.Error!);
        _audit?.Add(PosAuditLog.Create(sale.StoreId, sale.TillId,
            actorResult.Value.UserId, null, PosAuditLog.SaleRecalled, "Sale",
            sale.Id, null, $"value={sale.GrandTotal}").Value!);
        await _uow.SaveChangesAsync(ct);
        return Result<SaleResponse>.Success(SaleResponse.From(sale));
    }
}

public sealed record ListHeldSalesQuery(Guid StoreId, PosActor? Actor = null)
    : IQuery<IReadOnlyList<SaleResponse>>;

public sealed class ListHeldSalesQueryHandler
    : IRequestHandler<ListHeldSalesQuery, Result<IReadOnlyList<SaleResponse>>>
{
    private readonly ISaleRepository _sales;
    private readonly IUnitOfWork _uow;
    private readonly IPosAuditLogRepository? _audit;

    public ListHeldSalesQueryHandler(ISaleRepository sales, IUnitOfWork uow,
        IPosAuditLogRepository? audit = null)
    { _sales = sales; _uow = uow; _audit = audit; }

    public async Task<Result<IReadOnlyList<SaleResponse>>> Handle(
        ListHeldSalesQuery cmd, CancellationToken ct)
    {
        var actorResult = PosActor.Require(cmd.Actor);
        if (actorResult.IsFailure)
            return Result<IReadOnlyList<SaleResponse>>.Failure(actorResult.Error!);
        var scope = actorResult.Value!.RequireStore(cmd.StoreId);
        if (scope.IsFailure)
            return Result<IReadOnlyList<SaleResponse>>.Failure(scope.Error!);
        var held = await DayReportBuilder.ListAllAsync(_sales,
            s => s.StoreId == cmd.StoreId && s.Status == Sale.Held, ct);
        // Expiry sweep on read: an expired hold returns to DRAFT audited,
        // never stranded (S-E5.4). It still cannot complete into a closed
        // session (S-E5.2 guard at completion).
        var now = DateTimeOffset.UtcNow;
        var expired = held.Where(s => s.HoldExpiresAt is { } exp && exp < now)
            .ToList();
        foreach (var sale in expired)
        {
            sale.Recall(null);
            _audit?.Add(PosAuditLog.Create(sale.StoreId, sale.TillId,
                actorResult.Value.UserId, null, PosAuditLog.HoldExpired,
                "Sale", sale.Id, "Hold expired",
                $"value={sale.GrandTotal}").Value!);
        }
        if (expired.Count > 0) await _uow.SaveChangesAsync(ct);
        return Result<IReadOnlyList<SaleResponse>>.Success(
            held.Except(expired).Select(s => SaleResponse.From(s)).ToList());
    }
}

// ---------- Cash movements / no-sale (S-E5.5/S-E5.10) ----------

public sealed record RecordCashMovementCommand(
    RecordCashMovementRequest Request, PosActor? Actor = null,
    PosActor? Approver = null) : ICommand<CashMovementResponse>;

public sealed class RecordCashMovementCommandHandler
    : IRequestHandler<RecordCashMovementCommand, Result<CashMovementResponse>>
{
    private readonly ICashMovementRepository _movements;
    private readonly IDaySessionRepository _sessions;
    private readonly IShiftSessionRepository? _shifts;
    private readonly IUnitOfWork _uow;
    private readonly IPosAuditLogRepository? _audit;
    private readonly MoneyAuthorityOptions _options;

    public RecordCashMovementCommandHandler(ICashMovementRepository movements,
        IDaySessionRepository sessions, IUnitOfWork uow,
        IShiftSessionRepository? shifts = null,
        IPosAuditLogRepository? audit = null, MoneyAuthorityOptions? options = null)
    {
        _movements = movements; _sessions = sessions; _uow = uow;
        _shifts = shifts; _audit = audit; _options = options ?? new();
    }

    public async Task<Result<CashMovementResponse>> Handle(
        RecordCashMovementCommand cmd, CancellationToken ct)
    {
        var actorResult = PosActor.Require(cmd.Actor);
        if (actorResult.IsFailure)
            return Result<CashMovementResponse>.Failure(actorResult.Error!);
        var actor = actorResult.Value!;
        var session = await _sessions.GetByIdAsync(cmd.Request.DaySessionId, ct);
        if (session is null)
            return Result<CashMovementResponse>.Failure(
                Errors.NotFound("DaySession"));
        if (session.Status != DaySession.Open)
            return Result<CashMovementResponse>.Failure(Errors.Validation(
                "Drawer movements need an OPEN day session."));
        var scope = actor.RequireStore(session.StoreId);
        if (scope.IsFailure)
            return Result<CashMovementResponse>.Failure(scope.Error!);
        var type = cmd.Request.MovementType.Trim().ToUpperInvariant();
        Guid? approvedBy = null;
        if (CashMovement.NeedsApprovalAboveThreshold(type)
            && cmd.Request.Amount > _options.PayoutApprovalThreshold
            && !actor.Has("pos.drawer"))
        {
            var approver = PosActor.RequireApprover(actor, cmd.Approver,
                "pos.drawer", session.StoreId);
            if (approver.IsFailure)
                return Result<CashMovementResponse>.Failure(Errors.Forbidden(
                    $"{type} of {cmd.Request.Amount} exceeds the payout " +
                    $"threshold {_options.PayoutApprovalThreshold} — a " +
                    "manager (pos.drawer) must approve with their sign-in."));
            approvedBy = approver.Value!.UserId;
        }
        if (!string.IsNullOrWhiteSpace(cmd.Request.Denominations))
        {
            var counted = DenominationCounter.Sum(cmd.Request.Denominations);
            if (counted != cmd.Request.Amount)
                return Result<CashMovementResponse>.Failure(Errors.Validation(
                    "Denomination count must sum to the movement amount."));
        }
        Guid? shiftId = null;
        if (_shifts is not null)
        {
            var open = (await _shifts.ListAsync(
                sh => sh.TillId == session.TillId
                    && sh.Status == ShiftSession.Open
                    && sh.CashierId == actor.UserId,
                new PaginationParams(1, 1), ct)).Items.FirstOrDefault();
            shiftId = open?.Id;
        }
        var created = CashMovement.Create(session.Id, session.StoreId,
            session.TillId, shiftId, type, cmd.Request.Amount,
            cmd.Request.Reason, cmd.Request.Reference, actor.UserId,
            approvedBy, cmd.Request.Denominations);
        if (created.IsFailure)
            return Result<CashMovementResponse>.Failure(created.Error!);
        _movements.Add(created.Value!);
        _audit?.Add(PosAuditLog.Create(session.StoreId, session.TillId,
            actor.UserId, approvedBy, PosAuditLog.CashMovementRecorded,
            "CashMovement", created.Value!.Id, cmd.Request.Reason,
            $"{type} {cmd.Request.Amount} signed={created.Value.SignedAmount}").Value!);
        await _uow.SaveChangesAsync(ct);
        return Result<CashMovementResponse>.Success(
            CashMovementResponse.From(created.Value!));
    }
}

public sealed record NoSaleCommand(NoSaleRequest Request, PosActor? Actor = null)
    : ICommand<CashMovementResponse>;

public sealed class NoSaleCommandHandler
    : IRequestHandler<NoSaleCommand, Result<CashMovementResponse>>
{
    private readonly IDaySessionRepository _sessions;
    private readonly IUnitOfWork _uow;
    private readonly IPosAuditLogRepository? _audit;

    public NoSaleCommandHandler(IDaySessionRepository sessions, IUnitOfWork uow,
        IPosAuditLogRepository? audit = null)
    { _sessions = sessions; _uow = uow; _audit = audit; }

    public async Task<Result<CashMovementResponse>> Handle(NoSaleCommand cmd,
        CancellationToken ct)
    {
        var actorResult = PosActor.Require(cmd.Actor);
        if (actorResult.IsFailure)
            return Result<CashMovementResponse>.Failure(actorResult.Error!);
        var actor = actorResult.Value!;
        if (!actor.Has("pos.drawer"))
            return Result<CashMovementResponse>.Failure(Errors.Forbidden(
                "No-sale drawer open needs the pos.drawer permission."));
        var session = await _sessions.GetByIdAsync(cmd.Request.DaySessionId, ct);
        if (session is null)
            return Result<CashMovementResponse>.Failure(
                Errors.NotFound("DaySession"));
        var scope = actor.RequireStore(session.StoreId);
        if (scope.IsFailure)
            return Result<CashMovementResponse>.Failure(scope.Error!);
        if (string.IsNullOrWhiteSpace(cmd.Request.Reason))
            return Result<CashMovementResponse>.Failure(Errors.Validation(
                "No-sale drawer open needs a reason."));
        // Drawer opens only on a recorded event (S-E5.10): this audit row
        // is the record; the response tells the till to kick the drawer.
        var auditId = Guid.NewGuid();
        _audit?.Add(PosAuditLog.Create(session.StoreId, session.TillId,
            actor.UserId, null, PosAuditLog.NoSaleDrawerOpen, "DaySession",
            session.Id, cmd.Request.Reason, "drawerKick=true").Value!);
        await _uow.SaveChangesAsync(ct);
        return Result<CashMovementResponse>.Success(new CashMovementResponse(
            auditId, session.Id, session.StoreId, session.TillId, null,
            "NO_SALE", 0, 0, cmd.Request.Reason, null, actor.UserId, null,
            DateTimeOffset.UtcNow));
    }
}

// ---------- Tender removal (S-E2.8 correction) ----------

public sealed record RemoveSalePaymentCommand(Guid SaleId, Guid PaymentId,
    PosActor? Actor = null, string? Reason = null) : ICommand;

public sealed class RemoveSalePaymentCommandHandler
    : IRequestHandler<RemoveSalePaymentCommand, Result>
{
    private readonly ISaleRepository _sales;
    private readonly ISalePaymentRepository _payments;
    private readonly IUnitOfWork _uow;
    private readonly IPosAuditLogRepository? _audit;

    public RemoveSalePaymentCommandHandler(ISaleRepository sales,
        ISalePaymentRepository payments, IUnitOfWork uow,
        IPosAuditLogRepository? audit = null)
    { _sales = sales; _payments = payments; _uow = uow; _audit = audit; }

    public async Task<Result> Handle(RemoveSalePaymentCommand cmd,
        CancellationToken ct)
    {
        var sale = await _sales.GetByIdAsync(cmd.SaleId, ct);
        if (sale is null) return Result.Failure(Errors.NotFound("Sale"));
        if (sale.Status != Sale.Draft)
            return Result.Failure(Errors.Validation(
                "Tenders can only be corrected before completion."));
        var payment = await _payments.GetByIdAsync(cmd.PaymentId, ct);
        if (payment is null || payment.SaleId != cmd.SaleId)
            return Result.Failure(Errors.NotFound("SalePayment"));
        if (cmd.Actor is { UserId: var actorId } && actorId != Guid.Empty)
            _audit?.Add(PosAuditLog.Create(sale.StoreId, sale.TillId, actorId,
                null, PosAuditLog.TenderRemoved, "Sale", sale.Id, cmd.Reason,
                $"{payment.Method} {payment.Amount} ref={payment.Reference}").Value!);
        _payments.Remove(payment);
        await _uow.SaveChangesAsync(ct);
        return Result.Success();
    }
}

// ---------- Bill discount + promotion (S-E2.5/S-E2.6) ----------

public sealed record BillDiscountCommand(Guid SaleId, BillDiscountRequest Request,
    PosActor? Actor = null, PosActor? Approver = null)
    : ICommand<SaleResponse>;

public sealed class BillDiscountCommandHandler
    : IRequestHandler<BillDiscountCommand, Result<SaleResponse>>
{
    private readonly ISaleRepository _sales;
    private readonly ISaleLineRepository _lines;
    private readonly IUnitOfWork _uow;
    private readonly IPosAuditLogRepository? _audit;
    private readonly MoneyAuthorityOptions _options;

    public BillDiscountCommandHandler(ISaleRepository sales,
        ISaleLineRepository lines, IUnitOfWork uow,
        IPosAuditLogRepository? audit = null, MoneyAuthorityOptions? options = null)
    {
        _sales = sales; _lines = lines; _uow = uow; _audit = audit;
        _options = options ?? new();
    }

    public async Task<Result<SaleResponse>> Handle(BillDiscountCommand cmd,
        CancellationToken ct)
    {
        var actorResult = PosActor.Require(cmd.Actor);
        if (actorResult.IsFailure)
            return Result<SaleResponse>.Failure(actorResult.Error!);
        var actor = actorResult.Value!;
        var sale = await _sales.GetByIdAsync(cmd.SaleId, ct);
        if (sale is null)
            return Result<SaleResponse>.Failure(Errors.NotFound("Sale"));
        if (sale.Status != Sale.Draft)
            return Result<SaleResponse>.Failure(Errors.Validation(
                "Bill discount applies to a DRAFT sale only."));
        if (cmd.Request.Amount <= 0
            || string.IsNullOrWhiteSpace(cmd.Request.ReasonCode))
            return Result<SaleResponse>.Failure(Errors.Validation(
                "Bill discount needs an amount and a reason code."));
        var lines = await DayReportBuilder.ListAllAsync(_lines,
            l => l.SaleId == cmd.SaleId, ct);
        if (lines.Count == 0)
            return Result<SaleResponse>.Failure(Errors.Validation(
                "Add lines before a bill discount."));
        var gross = lines.Sum(l => l.Qty * l.UnitPrice);
        var cap = gross * _options.CashierDiscountCapPercent / 100m;
        Guid? approvedBy = null;
        if (sale.DiscountTotal + cmd.Request.Amount > cap
            && !actor.Has("pos.discount.override"))
        {
            var approver = PosActor.RequireApprover(actor, cmd.Approver,
                "pos.discount.override", sale.StoreId);
            if (approver.IsFailure)
                return Result<SaleResponse>.Failure(Errors.Forbidden(
                    "Total discount exceeds the cashier cap — manager " +
                    "approval (pos.discount.override) required."));
            approvedBy = approver.Value!.UserId;
        }
        var applied = Prorate(lines, cmd.Request.Amount, null);
        if (applied.IsFailure)
            return Result<SaleResponse>.Failure(applied.Error!);
        var recalculated = sale.Recalculate(lines);
        if (recalculated.IsFailure)
            return Result<SaleResponse>.Failure(recalculated.Error!);
        _audit?.Add(PosAuditLog.Create(sale.StoreId, sale.TillId, actor.UserId,
            approvedBy, PosAuditLog.BillDiscount, "Sale", sale.Id,
            cmd.Request.ReasonCode, $"amount={cmd.Request.Amount}").Value!);
        await _uow.SaveChangesAsync(ct);
        return Result<SaleResponse>.Success(SaleResponse.From(sale));
    }

    /// <summary>Prorates by line gross; last line takes the rounding
    /// remainder so shares sum exactly (tax/return maths preserved).</summary>
    internal static Result Prorate(List<SaleLine> lines, decimal amount,
        string? promotionCode)
    {
        var gross = lines.Sum(l => l.Qty * l.UnitPrice);
        if (gross <= 0 || amount > gross)
            return Result.Failure(Errors.Validation(
                "Discount cannot exceed the bill value."));
        var remaining = amount;
        for (var i = 0; i < lines.Count; i++)
        {
            var share = i == lines.Count - 1
                ? remaining
                : Math.Round(amount * (lines[i].Qty * lines[i].UnitPrice) / gross,
                    2, MidpointRounding.AwayFromZero);
            remaining -= share;
            var applied = lines[i].ApplyAdditionalDiscount(share, promotionCode);
            if (applied.IsFailure) return applied;
        }
        return Result.Success();
    }
}

public sealed record ApplyPromotionCommand(Guid SaleId,
    ApplyPromotionRequest Request, PosActor? Actor = null)
    : ICommand<SaleResponse>;

/// <summary>Basket promotion from the master pack (S-E2.6 thin slice):
/// the Pricing promotion payload may carry rule fields (percentOff,
/// thresholdAmount+amountOff, buyQty+getQty+skuId for BOGO). A promotion
/// without rule fields in the pack cannot be faked by manual discount —
/// it fails loudly until Pricing publishes the rules (full engine
/// S-E9.7). Applied promotion code is recorded per line.</summary>
public sealed class ApplyPromotionCommandHandler
    : IRequestHandler<ApplyPromotionCommand, Result<SaleResponse>>
{
    private readonly ISaleRepository _sales;
    private readonly ISaleLineRepository _lines;
    private readonly IMasterPackRepository? _pack;
    private readonly IUnitOfWork _uow;
    private readonly IPosAuditLogRepository? _audit;

    public ApplyPromotionCommandHandler(ISaleRepository sales,
        ISaleLineRepository lines, IUnitOfWork uow,
        IMasterPackRepository? pack = null,
        IPosAuditLogRepository? audit = null)
    {
        _sales = sales; _lines = lines; _uow = uow; _pack = pack;
        _audit = audit;
    }

    public async Task<Result<SaleResponse>> Handle(ApplyPromotionCommand cmd,
        CancellationToken ct)
    {
        var actorResult = PosActor.Require(cmd.Actor);
        if (actorResult.IsFailure)
            return Result<SaleResponse>.Failure(actorResult.Error!);
        var sale = await _sales.GetByIdAsync(cmd.SaleId, ct);
        if (sale is null)
            return Result<SaleResponse>.Failure(Errors.NotFound("Sale"));
        if (sale.Status != Sale.Draft)
            return Result<SaleResponse>.Failure(Errors.Validation(
                "Promotions apply to a DRAFT sale only."));
        if (_pack is null)
            return Result<SaleResponse>.Failure(Errors.Validation(
                "Promotion authority is not wired (no master pack)."));
        var code = cmd.Request.PromotionCode.Trim();
        var promo = (await _pack.ListItemsAsync("ALL", MasterPackItem.Promotion, ct))
            .FirstOrDefault(i => string.Equals(
                MoneyAuthorityResolver.ReadString(i.Payload, "code"), code,
                StringComparison.OrdinalIgnoreCase));
        if (promo is null)
            return Result<SaleResponse>.Failure(Errors.NotFound("Promotion"));
        var status = MoneyAuthorityResolver.ReadString(promo.Payload, "status");
        if (!string.Equals(status, "ACTIVE", StringComparison.OrdinalIgnoreCase))
            return Result<SaleResponse>.Failure(Errors.Validation(
                $"Promotion {code} is not ACTIVE."));
        var lines = await DayReportBuilder.ListAllAsync(_lines,
            l => l.SaleId == cmd.SaleId, ct);
        if (lines.Count == 0)
            return Result<SaleResponse>.Failure(Errors.Validation(
                "Add lines before applying a promotion."));
        var appliedCodes = lines
            .SelectMany(l => (l.PromotionCode ?? "").Split(',',
                StringSplitOptions.RemoveEmptyEntries))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (appliedCodes.Contains(code, StringComparer.OrdinalIgnoreCase))
            return Result<SaleResponse>.Failure(Errors.Conflict(
                $"Promotion {code} is already applied to this basket."));
        var packPromos = await _pack.ListItemsAsync("ALL", MasterPackItem.Promotion, ct);
        bool IsStackable(string promoCode) => packPromos.Any(i =>
            string.Equals(MoneyAuthorityResolver.ReadString(i.Payload, "code"),
                promoCode, StringComparison.OrdinalIgnoreCase)
            && MoneyAuthorityResolver.ReadBool(i.Payload, "stackable") == true);
        if (appliedCodes.Count > 0 && (!IsStackable(code)
                || appliedCodes.Any(c => !IsStackable(c))))
            return Result<SaleResponse>.Failure(Errors.Validation(
                "Promotion stacking refused: this promotion or an applied " +
                "promotion is exclusive (stackable=true required on all)."));

        var gross = lines.Sum(l => l.Qty * l.UnitPrice);
        // Stacked discounts apply to the remaining net, not the original gross.
        var netBasket = gross - lines.Sum(l => l.Discount);
        decimal discount;
        var percentOff = MoneyAuthorityResolver.ReadDecimal(promo.Payload, "percentOff");
        var threshold = MoneyAuthorityResolver.ReadDecimal(promo.Payload, "thresholdAmount");
        var amountOff = MoneyAuthorityResolver.ReadDecimal(promo.Payload, "amountOff");
        var buyQty = MoneyAuthorityResolver.ReadDecimal(promo.Payload, "buyQty");
        var getQty = MoneyAuthorityResolver.ReadDecimal(promo.Payload, "getQty");
        var promoSku = MoneyAuthorityResolver.ReadString(promo.Payload, "skuId");
        if (percentOff is > 0)
        {
            discount = Math.Round(netBasket * percentOff.Value / 100m, 2,
                MidpointRounding.AwayFromZero);
        }
        else if (threshold is > 0 && amountOff is > 0)
        {
            if (netBasket < threshold.Value)
                return Result<SaleResponse>.Failure(Errors.Validation(
                    $"Basket {netBasket:0.00} is below the {threshold.Value:0.00} " +
                    "promotion threshold."));
            discount = amountOff.Value;
        }
        else if (buyQty is > 0 && getQty is > 0
                 && Guid.TryParse(promoSku, out var skuId))
        {
            var eligible = lines.Where(l => l.SkuId == skuId).ToList();
            var qty = eligible.Sum(l => l.Qty);
            var freeUnits = Math.Floor(qty / (buyQty.Value + getQty.Value))
                * getQty.Value;
            if (freeUnits <= 0)
                return Result<SaleResponse>.Failure(Errors.Validation(
                    "Basket does not reach the BOGO quantity."));
            discount = Math.Round(freeUnits * eligible[0].UnitPrice, 2,
                MidpointRounding.AwayFromZero);
        }
        else
        {
            return Result<SaleResponse>.Failure(Errors.Validation(
                $"Promotion {code} has no rule fields in the master pack " +
                "(percentOff / threshold / BOGO) — it cannot be applied " +
                "until Pricing publishes its rules."));
        }

        var applied = BillDiscountCommandHandler.Prorate(lines,
            Math.Min(discount, netBasket), code.ToUpperInvariant());
        if (applied.IsFailure)
            return Result<SaleResponse>.Failure(applied.Error!);
        var recalculated = sale.Recalculate(lines);
        if (recalculated.IsFailure)
            return Result<SaleResponse>.Failure(recalculated.Error!);
        _audit?.Add(PosAuditLog.Create(sale.StoreId, sale.TillId,
            actorResult.Value!.UserId, null, PosAuditLog.PromotionApplied,
            "Sale", sale.Id, code, $"discount={discount}").Value!);
        await _uow.SaveChangesAsync(ct);
        return Result<SaleResponse>.Success(SaleResponse.From(sale));
    }
}

// ---------- X / Z reports (S-E5.7) ----------

public sealed record GetDayReportQuery(Guid DaySessionId, string Kind,
    PosActor? Actor = null) : IQuery<DayReportResponse>;

public sealed class GetDayReportQueryHandler
    : IRequestHandler<GetDayReportQuery, Result<DayReportResponse>>
{
    private readonly IDaySessionRepository _sessions;
    private readonly ISaleRepository _sales;
    private readonly ISaleLineRepository _lines;
    private readonly ISalePaymentRepository _payments;
    private readonly ICashMovementRepository? _movements;
    private readonly IDayCloseReportRepository? _reports;

    public GetDayReportQueryHandler(IDaySessionRepository sessions,
        ISaleRepository sales, ISaleLineRepository lines,
        ISalePaymentRepository payments,
        ICashMovementRepository? movements = null,
        IDayCloseReportRepository? reports = null)
    {
        _sessions = sessions; _sales = sales; _lines = lines;
        _payments = payments; _movements = movements; _reports = reports;
    }

    public async Task<Result<DayReportResponse>> Handle(GetDayReportQuery cmd,
        CancellationToken ct)
    {
        var actorResult = PosActor.Require(cmd.Actor);
        if (actorResult.IsFailure)
            return Result<DayReportResponse>.Failure(actorResult.Error!);
        var session = await _sessions.GetByIdAsync(cmd.DaySessionId, ct);
        if (session is null)
            return Result<DayReportResponse>.Failure(
                Errors.NotFound("DaySession"));
        var scope = actorResult.Value!.RequireStore(session.StoreId);
        if (scope.IsFailure)
            return Result<DayReportResponse>.Failure(scope.Error!);
        var kind = cmd.Kind.Trim().ToUpperInvariant();
        if (kind == "Z")
        {
            if (_reports is null)
                return Result<DayReportResponse>.Failure(Errors.Validation(
                    "Z reports are not wired."));
            var report = (await _reports.ListAsync(
                r => r.DaySessionId == session.Id,
                new PaginationParams(1, 1), ct)).Items.FirstOrDefault();
            if (report is null)
                return Result<DayReportResponse>.Failure(Errors.NotFound(
                    "DayCloseReport (day not closed yet — use X)"));
            return Result<DayReportResponse>.Success(new DayReportResponse(
                session.Id, "Z", report.ZNumber, report.Snapshot,
                report.PrintCount, report.PrintCount > 0));
        }
        // X: live, non-resetting.
        var movementRows = _movements is null
            ? new List<CashMovement>()
            : await DayReportBuilder.ListAllAsync(_movements,
                m => m.DaySessionId == session.Id, ct);
        var expected = await _sales.GetExpectedCashAsync(session, ct)
            + movementRows.Sum(m => m.SignedAmount);
        var snapshot = await DayReportBuilder.BuildAsync(_sales, _lines,
            _payments, movementRows, session, expected, null, ct);
        return Result<DayReportResponse>.Success(new DayReportResponse(
            session.Id, "X", null, snapshot, 0, false));
    }
}

public sealed record ReprintZCommand(Guid DaySessionId, PosActor? Actor = null)
    : ICommand<DayReportResponse>;

public sealed class ReprintZCommandHandler
    : IRequestHandler<ReprintZCommand, Result<DayReportResponse>>
{
    private readonly IDayCloseReportRepository _reports;
    private readonly IUnitOfWork _uow;
    private readonly IPosAuditLogRepository? _audit;

    public ReprintZCommandHandler(IDayCloseReportRepository reports,
        IUnitOfWork uow, IPosAuditLogRepository? audit = null)
    { _reports = reports; _uow = uow; _audit = audit; }

    public async Task<Result<DayReportResponse>> Handle(ReprintZCommand cmd,
        CancellationToken ct)
    {
        var actorResult = PosActor.Require(cmd.Actor);
        if (actorResult.IsFailure)
            return Result<DayReportResponse>.Failure(actorResult.Error!);
        if (!actorResult.Value!.Has("pos.reprint"))
            return Result<DayReportResponse>.Failure(Errors.Forbidden(
                "Z reprint needs the pos.reprint permission."));
        var report = (await _reports.ListAsync(
            r => r.DaySessionId == cmd.DaySessionId,
            new PaginationParams(1, 1), ct)).Items.FirstOrDefault();
        if (report is null)
            return Result<DayReportResponse>.Failure(
                Errors.NotFound("DayCloseReport"));
        var count = report.RecordPrint();
        _audit?.Add(PosAuditLog.Create(report.StoreId, report.TillId,
            actorResult.Value.UserId, null, PosAuditLog.ZReprinted,
            "DayCloseReport", report.Id, null,
            $"z={report.ZNumber} print={count} DUPLICATE").Value!);
        await _uow.SaveChangesAsync(ct);
        return Result<DayReportResponse>.Success(new DayReportResponse(
            report.DaySessionId, "Z", report.ZNumber, report.Snapshot,
            count, true));
    }
}

// ---------- Receipt (S-E5.9) ----------

public sealed record GetReceiptQuery(Guid SaleId, bool Reprint,
    PosActor? Actor = null) : IQuery<ReceiptResponse>;

public sealed class GetReceiptQueryHandler
    : IRequestHandler<GetReceiptQuery, Result<ReceiptResponse>>
{
    private readonly ISaleRepository _sales;
    private readonly ISaleLineRepository _lines;
    private readonly ISalePaymentRepository _payments;
    private readonly IUnitOfWork _uow;
    private readonly IPosAuditLogRepository? _audit;

    public GetReceiptQueryHandler(ISaleRepository sales,
        ISaleLineRepository lines, ISalePaymentRepository payments,
        IUnitOfWork uow, IPosAuditLogRepository? audit = null)
    {
        _sales = sales; _lines = lines; _payments = payments; _uow = uow;
        _audit = audit;
    }

    public async Task<Result<ReceiptResponse>> Handle(GetReceiptQuery cmd,
        CancellationToken ct)
    {
        var actorResult = PosActor.Require(cmd.Actor);
        if (actorResult.IsFailure)
            return Result<ReceiptResponse>.Failure(actorResult.Error!);
        var sale = await _sales.GetByIdAsync(cmd.SaleId, ct);
        if (sale is null)
            return Result<ReceiptResponse>.Failure(Errors.NotFound("Sale"));
        var scope = actorResult.Value!.RequireStore(sale.StoreId);
        if (scope.IsFailure)
            return Result<ReceiptResponse>.Failure(scope.Error!);
        var isDuplicate = sale.ReceiptPrintCount > 0;
        if (cmd.Reprint)
        {
            if (!actorResult.Value.Has("pos.reprint"))
                return Result<ReceiptResponse>.Failure(Errors.Forbidden(
                    "Receipt reprint needs the pos.reprint permission."));
            sale.RecordReceiptPrint();
            isDuplicate = sale.ReceiptPrintCount > 1;
            _audit?.Add(PosAuditLog.Create(sale.StoreId, sale.TillId,
                actorResult.Value.UserId, null,
                PosAuditLog.ReceiptReprinted, "Sale", sale.Id, null,
                $"invoice={sale.InvoiceNumber} print={sale.ReceiptPrintCount}").Value!);
            await _uow.SaveChangesAsync(ct);
        }
        var lines = await DayReportBuilder.ListAllAsync(_lines,
            l => l.SaleId == sale.Id, ct);
        var payments = await DayReportBuilder.ListAllAsync(_payments,
            p => p.SaleId == sale.Id, ct);
        return Result<ReceiptResponse>.Success(new ReceiptResponse(
            sale.Id, sale.InvoiceNumber, sale.InvoiceSeries,
            sale.InvoiceSerial, sale.StoreId, sale.TillId, sale.CustomerId,
            sale.Status, sale.IsTraining, sale.Subtotal, sale.DiscountTotal,
            sale.TaxTotal, sale.GrandTotal,
            lines.Select(SaleLineResponse.From).ToList(),
            payments.Select(SalePaymentResponse.From).ToList(),
            lines.Sum(l => l.CgstAmount), lines.Sum(l => l.SgstAmount),
            lines.Sum(l => l.IgstAmount), lines.Sum(l => l.CessAmount),
            sale.ReceiptPrintCount, isDuplicate,
            // Return QR payload: invoice identity for bill lookup
            // (rendering/printing is the till's peripheral layer).
            $"ANAYA-RETURN:{sale.StoreId}:{sale.InvoiceNumber}"));
    }
}

// ---------- Invoice series gaps / offline blocks (S-E2.7) ----------

public sealed record InvoiceGapsQuery(Guid StoreId, PosActor? Actor = null)
    : IQuery<InvoiceGapResponse>;

public sealed class InvoiceGapsQueryHandler
    : IRequestHandler<InvoiceGapsQuery, Result<InvoiceGapResponse>>
{
    private readonly ISaleRepository _sales;
    private readonly IInvoiceSeriesRepository _series;
    private readonly MoneyAuthorityOptions _options;

    public InvoiceGapsQueryHandler(ISaleRepository sales,
        IInvoiceSeriesRepository series, MoneyAuthorityOptions? options = null)
    { _sales = sales; _series = series; _options = options ?? new(); }

    public async Task<Result<InvoiceGapResponse>> Handle(InvoiceGapsQuery cmd,
        CancellationToken ct)
    {
        var fy = InvoiceSeries.FinancialYearFor(
            DateOnly.FromDateTime(DateTime.UtcNow));
        var series = (await _series.ListAsync(
            x => x.StoreId == cmd.StoreId && x.FinancialYear == fy
                && x.SeriesCode == _options.SeriesCode,
            new PaginationParams(1, 1), ct)).Items.FirstOrDefault();
        var allocatedUpTo = series is null ? 0 : series.NextSerial - 1;
        var used = (await DayReportBuilder.ListAllAsync(_sales,
                s => s.StoreId == cmd.StoreId
                    && s.InvoiceSeries == _options.SeriesCode
                    && s.InvoiceSerial != null, ct))
            .Select(s => s.InvoiceSerial!.Value).ToHashSet();
        var missing = Enumerable.Range(1, (int)Math.Min(allocatedUpTo, 100000))
            .Select(i => (long)i).Where(i => !used.Contains(i)).ToList();
        return Result<InvoiceGapResponse>.Success(new InvoiceGapResponse(
            cmd.StoreId, fy, _options.SeriesCode, allocatedUpTo, missing));
    }
}

public sealed record AllocateInvoiceBlockCommand(
    AllocateInvoiceBlockRequest Request, PosActor? Actor = null)
    : ICommand<InvoiceBlockResponse>;

public sealed class AllocateInvoiceBlockCommandHandler
    : IRequestHandler<AllocateInvoiceBlockCommand, Result<InvoiceBlockResponse>>
{
    private readonly IInvoiceSeriesRepository _series;
    private readonly IUnitOfWork _uow;
    private readonly MoneyAuthorityOptions _options;

    public AllocateInvoiceBlockCommandHandler(IInvoiceSeriesRepository series,
        IUnitOfWork uow, MoneyAuthorityOptions? options = null)
    { _series = series; _uow = uow; _options = options ?? new(); }

    public async Task<Result<InvoiceBlockResponse>> Handle(
        AllocateInvoiceBlockCommand cmd, CancellationToken ct)
    {
        var actorResult = PosActor.Require(cmd.Actor);
        if (actorResult.IsFailure)
            return Result<InvoiceBlockResponse>.Failure(actorResult.Error!);
        if (cmd.Request.Count is <= 0 or > 1000)
            return Result<InvoiceBlockResponse>.Failure(Errors.Validation(
                "Block count must be between 1 and 1000."));
        var scope = actorResult.Value!.RequireStore(cmd.Request.StoreId);
        if (scope.IsFailure)
            return Result<InvoiceBlockResponse>.Failure(scope.Error!);
        var fy = InvoiceSeries.FinancialYearFor(
            DateOnly.FromDateTime(DateTime.UtcNow));
        var series = (await _series.ListAsync(
            x => x.StoreId == cmd.Request.StoreId && x.FinancialYear == fy
                && x.SeriesCode == _options.SeriesCode,
            new PaginationParams(1, 1), ct)).Items.FirstOrDefault();
        if (series is null)
        {
            series = InvoiceSeries.Create(cmd.Request.StoreId, fy,
                _options.SeriesCode);
            _series.Add(series);
        }
        var first = series.AllocateBlock(cmd.Request.Count);
        await _uow.SaveChangesAsync(ct);
        return Result<InvoiceBlockResponse>.Success(new InvoiceBlockResponse(
            cmd.Request.StoreId, fy, _options.SeriesCode, first,
            first + cmd.Request.Count - 1));
    }
}
