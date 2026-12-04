using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using Anaya.Pos.Application.Cqrs;
using Anaya.Pos.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Pos.Application.Commands.DaySessions;

/// <summary>
/// Closes an OPEN day session with counted cash. ExpectedCash is computed
/// here, not typed: opening cash plus the cash taken on the day's COMPLETED
/// sales, capped per sale at its grand total — overpayment beyond the total
/// is change given back, not cash held. Only AUTHORISED and CAPTURED cash
/// payments count; VOIDED and RETURNED sales are excluded (their money went
/// back). Variance is ClosingCash minus ExpectedCash, so a short till shows
/// negative. Emits <c>PosDaySessionClosed</c>.
/// </summary>
public sealed record CloseDaySessionCommand(Guid DaySessionId, CloseDaySessionRequest Request)
    : ICommand<DaySessionResponse>;

public sealed class CloseDaySessionCommandValidator : AbstractValidator<CloseDaySessionCommand>
{
    public CloseDaySessionCommandValidator()
    {
        RuleFor(x => x.DaySessionId).NotEmpty();
        RuleFor(x => x.Request.ClosingCash).GreaterThanOrEqualTo(0);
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

    public CloseDaySessionCommandHandler(IDaySessionRepository sessions, ISaleRepository sales,
        ISalePaymentRepository payments, IUnitOfWork uow, IOutboxWriter outbox,
        ITenantProvider tenant)
    {
        _sessions = sessions;
        _sales = sales;
        _payments = payments;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<DaySessionResponse>> Handle(CloseDaySessionCommand cmd,
        CancellationToken ct)
    {
        var session = await _sessions.GetByIdAsync(cmd.DaySessionId, ct);
        if (session is null)
        {
            return Result<DaySessionResponse>.Failure(Errors.NotFound("DaySession"));
        }

        if (session.Status != Domain.DaySession.Open)
        {
            return Result<DaySessionResponse>.Failure(Errors.Validation(
                $"Only an OPEN day session can be closed (current status: {session.Status})."));
        }

        var expectedCash = await ComputeExpectedCashAsync(session, ct);

        var closed = session.Close(cmd.Request.ClosingCash, expectedCash);
        if (closed.IsFailure)
        {
            return Result<DaySessionResponse>.Failure(closed.Error!);
        }

        await _outbox.AddAsync("DaySession", session.Id, nameof(PosDaySessionClosed),
            new PosDaySessionClosed(_tenant.TenantId, session.Id, session.StoreId,
                session.TillId, session.ClosingCash!.Value, session.ExpectedCash!.Value,
                session.Variance!.Value, DateTimeOffset.UtcNow), ct);

        await _uow.SaveChangesAsync(ct);
        return Result<DaySessionResponse>.Success(DaySessionResponse.From(session));
    }

    private async Task<decimal> ComputeExpectedCashAsync(Domain.DaySession session,
        CancellationToken ct)
    {
        var expected = session.OpeningCash;
        var page = 1;
        while (true)
        {
            var sales = await _sales.ListAsync(
                s => s.DaySessionId == session.Id && s.Status == Domain.Sale.Completed,
                new PaginationParams(page, 100), ct);
            foreach (var sale in sales.Items)
            {
                var payments = await _payments.ListAsync(
                    p => p.SaleId == sale.Id && p.Method == Domain.SalePayment.Cash
                        && (p.Status == Domain.SalePayment.Authorised
                            || p.Status == Domain.SalePayment.Captured),
                    new PaginationParams(1, 100), ct);
                var cashPaid = payments.Items.Sum(p => p.Amount);
                expected += Math.Min(cashPaid, sale.GrandTotal);
            }

            if (sales.Items.Count < 100)
            {
                break;
            }

            page++;
        }

        return expected;
    }
}
