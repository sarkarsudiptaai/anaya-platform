using Anaya.Shared.Kernel;
using Anaya.Pos.Application.Cqrs;
using Anaya.Pos.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Pos.Application.Commands.Sales;

/// <summary>
/// Moves a payment through its lifecycle: AUTHORISED → CAPTURED or FAILED,
/// CAPTURED → REFUNDED. FAILED and REFUNDED are terminal. No sale-state
/// gate: a capture or a refund routinely happens after the sale completes.
/// </summary>
public sealed record UpdateSalePaymentStatusCommand(Guid SalePaymentId,
    UpdateSalePaymentStatusRequest Request) : ICommand<SalePaymentResponse>;

public sealed class UpdateSalePaymentStatusCommandValidator
    : AbstractValidator<UpdateSalePaymentStatusCommand>
{
    public UpdateSalePaymentStatusCommandValidator()
    {
        RuleFor(x => x.SalePaymentId).NotEmpty();
        RuleFor(x => x.Request.Status).NotEmpty()
            .Must(s => Domain.SalePayment.Statuses.Contains(s.Trim().ToUpperInvariant()))
            .WithMessage("Status must be AUTHORISED, CAPTURED, FAILED or REFUNDED.");
    }
}

public sealed class UpdateSalePaymentStatusCommandHandler
    : IRequestHandler<UpdateSalePaymentStatusCommand, Result<SalePaymentResponse>>
{
    private readonly ISalePaymentRepository _payments;
    private readonly IUnitOfWork _uow;

    public UpdateSalePaymentStatusCommandHandler(ISalePaymentRepository payments,
        IUnitOfWork uow)
    {
        _payments = payments;
        _uow = uow;
    }

    public async Task<Result<SalePaymentResponse>> Handle(UpdateSalePaymentStatusCommand cmd,
        CancellationToken ct)
    {
        var payment = await _payments.GetByIdAsync(cmd.SalePaymentId, ct);
        if (payment is null)
        {
            return Result<SalePaymentResponse>.Failure(Errors.NotFound("SalePayment"));
        }

        var changed = payment.ChangeStatus(cmd.Request.Status);
        if (changed.IsFailure)
        {
            return Result<SalePaymentResponse>.Failure(changed.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result<SalePaymentResponse>.Success(SalePaymentResponse.From(payment));
    }
}
