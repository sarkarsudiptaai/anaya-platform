using Anaya.Shared.Kernel;
using Anaya.Pos.Application.Cqrs;
using Anaya.Pos.Application.Repositories;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Pos.Application.Commands.Sales;

/// <summary>
/// Creates a DRAFT sale against an OPEN day session. InvoiceNumber and
/// IdempotencyKey are both unique — a duplicate returns 409, and a repeated
/// idempotency key returns the original sale instead of creating a second
/// one. No outbox event: a DRAFT sale is internal until it completes.
/// </summary>
public sealed record CreateSaleCommand(CreateSaleRequest Request, PosActor? Actor = null)
    : ICommand<SaleResponse>;

public sealed class CreateSaleCommandValidator : AbstractValidator<CreateSaleCommand>
{
    public CreateSaleCommandValidator()
    {
        RuleFor(x => x.Request.InvoiceNumber).MaximumLength(64);
        RuleFor(x => x.Request.StoreId).NotEmpty();
        RuleFor(x => x.Request.TillId).NotEmpty();
        RuleFor(x => x.Request.DaySessionId).NotEmpty();
        RuleFor(x => x.Request.CustomerId).NotEmpty().When(x => x.Request.CustomerId.HasValue);
        RuleFor(x => x.Request.IdempotencyKey).NotEmpty().MaximumLength(128);
    }
}

public sealed class CreateSaleCommandHandler
    : IRequestHandler<CreateSaleCommand, Result<SaleResponse>>
{
    private readonly ISaleRepository _sales;
    private readonly IDaySessionRepository _sessions;
    private readonly IUnitOfWork _uow;
    private readonly IDeviceRepository? _devices;
    private readonly IShiftSessionRepository? _shifts;

    public CreateSaleCommandHandler(ISaleRepository sales, IDaySessionRepository sessions,
        IUnitOfWork uow, IDeviceRepository? devices = null,
        IShiftSessionRepository? shifts = null)
    {
        _sales = sales;
        _sessions = sessions;
        _uow = uow;
        _devices = devices;
        _shifts = shifts;
    }

    public async Task<Result<SaleResponse>> Handle(CreateSaleCommand cmd, CancellationToken ct)
    {
        var actorResult = PosActor.Require(cmd.Actor);
        if (actorResult.IsFailure)
        {
            return Result<SaleResponse>.Failure(actorResult.Error!);
        }

        var request = cmd.Request;
        if (request.IsTraining && !actorResult.Value!.Has("pos.training"))
        {
            return Result<SaleResponse>.Failure(Errors.Forbidden(
                "Training mode needs the pos.training permission."));
        }

        var session = await _sessions.GetByIdAsync(request.DaySessionId, ct);
        if (session is null)
        {
            return Result<SaleResponse>.Failure(Errors.NotFound("DaySession"));
        }

        if (session.Status != Domain.DaySession.Open)
        {
            return Result<SaleResponse>.Failure(Errors.Validation(
                $"A sale belongs to an OPEN day session (current status: {session.Status})."));
        }

        // Store/till consistency + user store scope (S-E2.11): a sale cannot
        // claim a different store/till than its session, and the cashier
        // must be assigned to that store.
        if (request.StoreId != session.StoreId || request.TillId != session.TillId)
        {
            return Result<SaleResponse>.Failure(Errors.Validation(
                "Sale store/till must match the day session's store/till."));
        }

        // S-E3.1: revoke takes effect at sale too, not only at day-open.
        var deviceGuard = await DeviceGuard.RequireActiveTillAsync(
            _devices, session.StoreId, session.TillId, ct);
        if (deviceGuard.IsFailure)
        {
            return Result<SaleResponse>.Failure(deviceGuard.Error!);
        }

        var scope = actorResult.Value!.RequireStore(session.StoreId);
        if (scope.IsFailure)
        {
            return Result<SaleResponse>.Failure(scope.Error!);
        }

        // S-E2.7: empty/"AUTO" = server allocates at completion; the
        // draft carries a placeholder that burns no serial. An explicit
        // number (offline/legacy) is still honoured and uniqueness-checked
        // within the store.
        var autoInvoice = string.IsNullOrWhiteSpace(request.InvoiceNumber)
            || string.Equals(request.InvoiceNumber.Trim(), "AUTO",
                StringComparison.OrdinalIgnoreCase);
        var invoiceNumber = autoInvoice
            ? $"DRAFT-{Guid.NewGuid():N}"[..14]
            : request.InvoiceNumber.Trim();
        if (!autoInvoice && await _sales.ExistsAsync(
                s => s.StoreId == request.StoreId
                    && s.InvoiceNumber == invoiceNumber, ct))
        {
            return Result<SaleResponse>.Failure(Errors.Conflict(
                $"Invoice {invoiceNumber} already exists at this store."));
        }

        var existing = await _sales.ListAsync(s => s.IdempotencyKey == request.IdempotencyKey,
            new PaginationParams(1, 1), ct);
        if (existing.Total > 0)
        {
            return Result<SaleResponse>.SuccessReplay(SaleResponse.From(existing.Items[0]));
        }

        var created = Domain.Sale.Create(invoiceNumber, request.StoreId,
            request.TillId, request.DaySessionId, request.CustomerId, request.OfflineCreated,
            request.IdempotencyKey);
        if (created.IsFailure)
        {
            return Result<SaleResponse>.Failure(created.Error!);
        }

        var sale = created.Value!;
        // S-E5.3: cashier id on every sale; shift stamped when the actor
        // has an open shift on this till (another cashier's open shift
        // blocks selling until handover).
        Guid? shiftId = null;
        if (_shifts is not null)
        {
            var openShift = (await _shifts.ListAsync(
                sh => sh.TillId == session.TillId
                    && sh.Status == Domain.ShiftSession.Open,
                new PaginationParams(1, 1), ct)).Items.FirstOrDefault();
            if (openShift is not null)
            {
                if (openShift.CashierId != actorResult.Value!.UserId)
                {
                    return Result<SaleResponse>.Failure(Errors.Conflict(
                        "Another cashier's shift is open on this till. " +
                        "They must sign off (blind handover) before you sell."));
                }
                shiftId = openShift.Id;
            }
        }
        sale.StampCashier(actorResult.Value!.UserId, shiftId, request.IsTraining);
        if (request.CustomerId.HasValue)
        {
            // Phone snapshot at attach (Slice 10 Part B); draft attach.
            sale.AttachCustomer(request.CustomerId, request.CustomerPhone,
                allowAfterCompletion: false);
        }
        _sales.Add(sale);

        try
        {
            await _uow.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (PostgresExceptionHelper.IsUniqueViolation(ex))
        {
            return Result<SaleResponse>.Failure(Errors.Conflict(
                $"Sale {invoiceNumber} already exists."));
        }

        return Result<SaleResponse>.Success(SaleResponse.From(sale));
    }
}
