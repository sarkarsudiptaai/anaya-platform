using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using Anaya.Pos.Application.Cqrs;
using Anaya.Pos.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Pos.Application.Commands.Sales;

/// <summary>
/// Completes a DRAFT sale: it must have at least one line, and the payments
/// that count (AUTHORISED or CAPTURED — a FAILED payment never did, a
/// REFUNDED one has been given back) must cover the grand total. Overpayment
/// is allowed — the excess is change given back. Emits
/// <c>PosSaleCompleted</c> with the lines, so Inventory can post the stock
/// out and consume the reservation without a follow-up read (the same shape
/// as ProcurementGoodsReceived). A completed sale's charged prices stand even
/// if master prices change later.
/// </summary>
public sealed record CompleteSaleCommand(Guid SaleId, PosActor? Actor = null)
    : ICommand<SaleResponse>;

public sealed class CompleteSaleCommandValidator : AbstractValidator<CompleteSaleCommand>
{
    public CompleteSaleCommandValidator()
    {
        RuleFor(x => x.SaleId).NotEmpty();
    }
}

public sealed class CompleteSaleCommandHandler
    : IRequestHandler<CompleteSaleCommand, Result<SaleResponse>>
{
    private readonly ISaleRepository _sales;
    private readonly ISaleLineRepository _lines;
    private readonly ISalePaymentRepository _payments;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;
    private readonly IDaySessionRepository? _sessions;

    public CompleteSaleCommandHandler(ISaleRepository sales, ISaleLineRepository lines,
        ISalePaymentRepository payments, IUnitOfWork uow, IOutboxWriter outbox,
        ITenantProvider tenant, IDaySessionRepository? sessions = null)
    {
        _sales = sales;
        _lines = lines;
        _payments = payments;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
        _sessions = sessions;
    }

    public async Task<Result<SaleResponse>> Handle(CompleteSaleCommand cmd, CancellationToken ct)
    {
        var actorResult = PosActor.Require(cmd.Actor);
        if (actorResult.IsFailure)
        {
            return Result<SaleResponse>.Failure(actorResult.Error!);
        }

        var sale = await _sales.GetByIdAsync(cmd.SaleId, ct);
        if (sale is null)
        {
            return Result<SaleResponse>.Failure(Errors.NotFound("Sale"));
        }

        if (sale.Status != Domain.Sale.Draft)
        {
            return Result<SaleResponse>.Failure(Errors.Validation(
                $"Only a DRAFT sale can be completed (current status: {sale.Status})."));
        }

        var scope = actorResult.Value!.RequireStore(sale.StoreId);
        if (scope.IsFailure)
        {
            return Result<SaleResponse>.Failure(scope.Error!);
        }

        // Completion only in an OPEN session (S-E5.2): a draft left over a
        // close cannot complete into a closed day.
        if (_sessions is not null && sale.DaySessionId.HasValue)
        {
            var session = await _sessions.GetByIdAsync(sale.DaySessionId.Value, ct);
            if (session is null || session.Status != Domain.DaySession.Open)
            {
                return Result<SaleResponse>.Failure(Errors.Validation(
                    "This sale's day session is not OPEN — it cannot be completed. Start a new sale in the open day."));
            }
        }

        var lines = await ListLinesAsync(cmd.SaleId, ct);
        if (lines.Count == 0)
        {
            return Result<SaleResponse>.Failure(Errors.Validation(
                "A sale cannot be completed without at least one line."));
        }

        // Aggregate sum (S-E2.12): no 100-payment page-and-sum ceiling.
        var covered = await _payments.SumCountingTowardTotalAsync(cmd.SaleId, ct);
        if (covered < sale.GrandTotal)
        {
            return Result<SaleResponse>.Failure(Errors.Validation(
                $"Payments of {covered} do not cover the sale total of {sale.GrandTotal}."));
        }

        var completed = sale.Complete();
        if (completed.IsFailure)
        {
            return Result<SaleResponse>.Failure(completed.Error!);
        }

        await _outbox.AddAsync("Sale", sale.Id, nameof(PosSaleCompleted),
            new PosSaleCompleted(_tenant.TenantId, sale.Id, sale.InvoiceNumber,
                sale.StoreId, sale.TillId, sale.DaySessionId!.Value, sale.GrandTotal,
                lines.Select(l => new PosSaleLineItem(l.SkuId, l.Qty, l.BatchId)).ToList(),
                DateTimeOffset.UtcNow), ct);

        await _uow.SaveChangesAsync(ct);
        return Result<SaleResponse>.Success(SaleResponse.From(sale));
    }

    private async Task<List<Domain.SaleLine>> ListLinesAsync(Guid saleId,
        CancellationToken ct)
    {
        var lines = new List<Domain.SaleLine>();
        var page = 1;
        while (true)
        {
            var batch = await _lines.ListAsync(l => l.SaleId == saleId,
                new PaginationParams(page, 100), ct);
            lines.AddRange(batch.Items);
            if (batch.Items.Count < 100)
            {
                break;
            }

            page++;
        }

        return lines;
    }
}
