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
/// cash-only). Slice 10 Part B: CREDIT/POINTS/COUPON only against an
/// identified customer on the sale (fail-closed, never walk-in);
/// CREDIT reference must BE the customer id (free-text credit reference
/// retired) + due date, and the udhaar limit itself is enforced by the
/// Customer debit at completion; POINTS reference carries the points
/// claim ("PTS:{saleId}:{points}"), COUPON reference is the coupon code
/// (single-use uniqueness). Redeem/debit against Customer happens at
/// completion and the tender captures only after it succeeds. Tender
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
            .WithMessage("Method must be CASH, UPI, CARD, VOUCHER, CREDIT, POINTS, COUPON or GIFT_CARD.");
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

    /// <summary>POINTS claim reference: PTS:{saleId}:{points&gt;0} — unique
    /// per sale so the tender-reference guard never collides across bills,
    /// and the completion orchestration can read the points to redeem.</summary>
    public static bool IsPointsReference(string? reference, Guid saleId)
    {
        if (string.IsNullOrWhiteSpace(reference)) return false;
        var parts = reference.Trim().Split(':');
        return parts.Length == 3
            && parts[0].Equals("PTS", StringComparison.OrdinalIgnoreCase)
            && Guid.TryParse(parts[1], out var refSale) && refSale == saleId
            && int.TryParse(parts[2], out var points) && points > 0;
    }

    public static int PointsFromReference(string? reference) =>
        reference is not null
            && int.TryParse(reference.Trim().Split(':').ElementAtOrDefault(2),
                out var points) && points > 0 ? points : 0;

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
                or Domain.SalePayment.Voucher or Domain.SalePayment.Points
                or Domain.SalePayment.Coupon or Domain.SalePayment.GiftCard
            && string.IsNullOrWhiteSpace(request.Reference))
        {
            return Result<SalePaymentResponse>.Failure(Errors.Validation(
                $"{method} payment needs its transaction/voucher reference."));
        }
        if (Domain.SalePayment.RequiresCustomer(method) && sale.CustomerId is null)
        {
            return Result<SalePaymentResponse>.Failure(Errors.Validation(
                $"{method} tender needs an identified customer on the sale " +
                "— attach the customer by phone first (walk-in cannot " +
                "take credit, points or coupon tenders)."));
        }
        if (method == Domain.SalePayment.Credit)
        {
            if (request.DueDate is null)
                return Result<SalePaymentResponse>.Failure(Errors.Validation(
                    "CREDIT tender needs a due date."));
            // Free-text credit reference retired (Slice 10 Part B): the
            // reference, when given, must be the attached customer id.
            if (!string.IsNullOrWhiteSpace(request.Reference)
                && (!Guid.TryParse(request.Reference.Trim(), out var refCustomer)
                    || refCustomer != sale.CustomerId!.Value))
                return Result<SalePaymentResponse>.Failure(Errors.Validation(
                    "CREDIT reference must be the attached customer id — " +
                    "free-text credit references are not accepted."));
        }
        if (method == Domain.SalePayment.Points
            && !IsPointsReference(request.Reference, cmd.SaleId))
        {
            return Result<SalePaymentResponse>.Failure(Errors.Validation(
                "POINTS reference must carry the points claim as " +
                "PTS:{saleId}:{points}."));
        }
        if (method == Domain.SalePayment.GiftCard
            && (request.Reference!.Trim().Length is < 4 or > 64))
        {
            return Result<SalePaymentResponse>.Failure(Errors.Validation(
                "GIFT_CARD reference must be the gift card code (4-64 characters). " +
                "Validate/redeem it in Finance before capturing this tender."));
        }
        if (!string.IsNullOrWhiteSpace(request.Reference)
            && method != Domain.SalePayment.Cash
            && method != Domain.SalePayment.GiftCard)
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
        var tenderReference = method == Domain.SalePayment.Credit
            ? sale.CustomerId!.Value.ToString()
            : method is Domain.SalePayment.Coupon or Domain.SalePayment.GiftCard
                ? request.Reference!.Trim().ToUpperInvariant()
                : request.Reference;
        var created = Domain.SalePayment.Create(cmd.SaleId, request.Method, request.Amount,
            tenderReference, request.Status);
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
