using Anaya.Shared.Kernel;
using Anaya.Pos.Application.Cqrs;
using Anaya.Pos.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Pos.Application.Commands.Sales;

/// <summary>
/// Adds a payment to a DRAFT sale (split tender, S-E2.8/S-E2.9). Tender
/// rules: electronic tenders (UPI/CARD/VOUCHER) need a reference and the
/// reference is unique — the same UPI/voucher reference cannot spend
/// twice; non-cash tenders are capped at the grand total (change is
/// cash-only); CREDIT needs a linked customer and a due date. Tender
/// correction pre-completion is remove + re-add (audited).
/// </summary>
public sealed record AddSalePaymentCommand(Guid SaleId, AddSalePaymentRequest Request,
    PosActor? Actor = null)
    : ICommand<SalePaymentResponse>;

public sealed class AddSalePaymentCommandValidator : AbstractValidator<AddSalePaymentCommand>
{
    public AddSalePaymentCommandValidator()
    {
        RuleFor(x => x.SaleId).NotEmpty();
        RuleFor(x => x.Request.Method).NotEmpty()
            .Must(m => Domain.SalePayment.Methods.Contains(m.Trim().ToUpperInvariant()))
            .WithMessage("Method must be CASH, UPI, CARD, VOUCHER or CREDIT.");
        RuleFor(x => x.Request.Amount).GreaterThan(0);
        RuleFor(x => x.Request.Status).Must(s => s is null
                || Domain.SalePayment.Statuses.Contains(s.Trim().ToUpperInvariant()))
            .WithMessage("Status must be AUTHORISED, CAPTURED, FAILED or REFUNDED.");
    }
}

public sealed class AddSalePaymentCommandHandler
    : IRequestHandler<AddSalePaymentCommand, Result<SalePaymentResponse>>
{
    private readonly ISaleRepository _sales;
    private readonly ISalePaymentRepository _payments;
    private readonly IUnitOfWork _uow;

    public AddSalePaymentCommandHandler(ISaleRepository sales, ISalePaymentRepository payments,
        IUnitOfWork uow)
    {
        _sales = sales;
        _payments = payments;
        _uow = uow;
    }

    private async Task<List<Domain.SalePayment>> ListPaymentsAsync(Guid saleId,
        CancellationToken ct)
    {
        var all = new List<Domain.SalePayment>();
        var page = 1;
        while (true)
        {
            var batch = await _payments.ListAsync(p => p.SaleId == saleId,
                new PaginationParams(page, 100), ct);
            all.AddRange(batch.Items);
            if (batch.Items.Count < 100) break;
            page++;
        }
        return all;
    }

    public async Task<Result<SalePaymentResponse>> Handle(AddSalePaymentCommand cmd,
        CancellationToken ct)
    {
        var sale = await _sales.GetByIdAsync(cmd.SaleId, ct);
        if (sale is null)
        {
            return Result<SalePaymentResponse>.Failure(Errors.NotFound("Sale"));
        }

        if (sale.Status != Domain.Sale.Draft)
        {
            return Result<SalePaymentResponse>.Failure(Errors.Validation(
                $"Payments can only be added to a DRAFT sale (current status: {sale.Status})."));
        }

        var request = cmd.Request;
        var method = request.Method.Trim().ToUpperInvariant();
        if (method is Domain.SalePayment.Upi or Domain.SalePayment.Card
                or Domain.SalePayment.Voucher
            && string.IsNullOrWhiteSpace(request.Reference))
        {
            return Result<SalePaymentResponse>.Failure(Errors.Validation(
                $"{method} payment needs its transaction/voucher reference."));
        }
        if (method == Domain.SalePayment.Credit)
        {
            if (sale.CustomerId is null)
                return Result<SalePaymentResponse>.Failure(Errors.Validation(
                    "CREDIT tender needs a linked customer on the sale."));
            if (request.DueDate is null)
                return Result<SalePaymentResponse>.Failure(Errors.Validation(
                    "CREDIT tender needs a due date."));
        }
        if (!string.IsNullOrWhiteSpace(request.Reference)
            && method != Domain.SalePayment.Cash)
        {
            var reference = request.Reference.Trim();
            var duplicate = await _payments.ExistsAsync(
                p => p.Method == method && p.Reference == reference
                    && p.Status != Domain.SalePayment.Failed, ct);
            if (duplicate)
                return Result<SalePaymentResponse>.Failure(Errors.Conflict(
                    $"{method} reference {reference} has already been used — " +
                    "a tender reference spends once."));
        }
        if (method != Domain.SalePayment.Cash && sale.GrandTotal > 0)
        {
            var existing = await ListPaymentsAsync(cmd.SaleId, ct);
            var nonCash = existing
                .Where(p => p.Method != Domain.SalePayment.Cash
                    && Domain.SalePayment.CountsTowardTotal(p.Status))
                .Sum(p => p.Amount);
            if (nonCash + request.Amount > sale.GrandTotal)
                return Result<SalePaymentResponse>.Failure(Errors.Validation(
                    $"Non-cash tenders ({nonCash + request.Amount}) cannot " +
                    $"exceed the bill total ({sale.GrandTotal}) — change is " +
                    "given in cash only."));
        }
        var created = Domain.SalePayment.Create(cmd.SaleId, request.Method, request.Amount,
            request.Reference, request.Status);
        if (created.IsFailure)
        {
            return Result<SalePaymentResponse>.Failure(created.Error!);
        }

        var payment = created.Value!;
        payment.SetDueDate(request.DueDate);
        _payments.Add(payment);
        await _uow.SaveChangesAsync(ct);
        return Result<SalePaymentResponse>.Success(SalePaymentResponse.From(payment));
    }
}
