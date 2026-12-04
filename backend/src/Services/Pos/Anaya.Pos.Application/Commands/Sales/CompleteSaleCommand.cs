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
public sealed record CompleteSaleCommand(Guid SaleId) : ICommand<SaleResponse>;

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

    public CompleteSaleCommandHandler(ISaleRepository sales, ISaleLineRepository lines,
        ISalePaymentRepository payments, IUnitOfWork uow, IOutboxWriter outbox,
        ITenantProvider tenant)
    {
        _sales = sales;
        _lines = lines;
        _payments = payments;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<SaleResponse>> Handle(CompleteSaleCommand cmd, CancellationToken ct)
    {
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

        var lines = await ListLinesAsync(cmd.SaleId, ct);
        if (lines.Count == 0)
        {
            return Result<SaleResponse>.Failure(Errors.Validation(
                "A sale cannot be completed without at least one line."));
        }

        var payments = await _payments.ListAsync(p => p.SaleId == cmd.SaleId,
            new PaginationParams(1, 100), ct);
        var covered = payments.Items
            .Where(p => Domain.SalePayment.CountsTowardTotal(p.Status))
            .Sum(p => p.Amount);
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
