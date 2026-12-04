using Anaya.Shared.Kernel;
using Anaya.Pos.Application.Cqrs;
using Anaya.Pos.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Pos.Application.Commands.Sales;

/// <summary>
/// Adds a payment to a DRAFT sale. Payments are recorded while the sale is
/// open; a payment captured or refunded after completion moves by status
/// change, not by adding a new row. The status defaults to AUTHORISED when
/// not given.
/// </summary>
public sealed record AddSalePaymentCommand(Guid SaleId, AddSalePaymentRequest Request)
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
        var created = Domain.SalePayment.Create(cmd.SaleId, request.Method, request.Amount,
            request.Reference, request.Status);
        if (created.IsFailure)
        {
            return Result<SalePaymentResponse>.Failure(created.Error!);
        }

        var payment = created.Value!;
        _payments.Add(payment);
        await _uow.SaveChangesAsync(ct);
        return Result<SalePaymentResponse>.Success(SalePaymentResponse.From(payment));
    }
}
