using Anaya.Finance.Application.Cqrs;
using Anaya.Finance.Application.Repositories;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Finance.Application.Commands.Payments;

/// <summary>
/// Records a payment against exactly one payable or one receivable. The
/// payment cannot exceed the outstanding amount (amount − payments so
/// far) — an overpayment is a 400, not a credit. The parent's status is
/// recomputed in the same unit of work (OPEN → PARTIAL → PAID, including
/// from OVERDUE), so the status and the payment rows can never disagree.
/// Emits <c>PaymentRecorded</c>. A payment is a record: it is never edited
/// and never deleted.
///
/// Known limit, same class as the uniqueness race fallback: the
/// outstanding check is a read-then-write, so two concurrent payments
/// against the same parent could both pass the cap. The DDL carries no
/// guard for it, and this codebase takes no row locks in handlers.
/// </summary>
public sealed record CreatePaymentCommand(CreatePaymentRequest Request)
    : ICommand<PaymentResponse>;

public sealed class CreatePaymentCommandValidator : AbstractValidator<CreatePaymentCommand>
{
    public CreatePaymentCommandValidator()
    {
        RuleFor(x => x.Request.Amount).GreaterThan(0);
        RuleFor(x => x.Request.Method).NotEmpty().MaximumLength(32);
        RuleFor(x => x.Request.PaidAt).NotEqual(default(DateTimeOffset));
        RuleFor(x => x.Request.Reference).MaximumLength(200)
            .When(x => x.Request.Reference is not null);
    }
}

public sealed class CreatePaymentCommandHandler
    : IRequestHandler<CreatePaymentCommand, Result<PaymentResponse>>
{
    private readonly IPaymentRepository _payments;
    private readonly IPayableRepository _payables;
    private readonly IReceivableRepository _receivables;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public CreatePaymentCommandHandler(IPaymentRepository payments,
        IPayableRepository payables, IReceivableRepository receivables,
        IUnitOfWork uow, IOutboxWriter outbox, ITenantProvider tenant)
    {
        _payments = payments;
        _payables = payables;
        _receivables = receivables;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<PaymentResponse>> Handle(CreatePaymentCommand cmd,
        CancellationToken ct)
    {
        var request = cmd.Request;

        var created = Domain.Payment.Create(request.PayableId, request.ReceivableId,
            request.Amount, request.Method, request.PaidAt, request.Reference);
        if (created.IsFailure)
        {
            return Result<PaymentResponse>.Failure(created.Error!);
        }

        decimal outstandingAfter;

        if (request.PayableId.HasValue)
        {
            var payable = await _payables.GetByIdAsync(request.PayableId.Value, ct);
            if (payable is null)
            {
                return Result<PaymentResponse>.Failure(Errors.NotFound("Payable"));
            }

            var paidSoFar = await PaymentHelpers.SumPaymentsForPayableAsync(
                _payments, payable.Id, ct);
            if (request.Amount > payable.Amount - paidSoFar)
            {
                return Result<PaymentResponse>.Failure(Errors.Validation(
                    $"Payment {request.Amount} exceeds the outstanding amount " +
                    $"{payable.Amount - paidSoFar} on this payable."));
            }

            var payment = created.Value!;
            _payments.Add(payment);

            var applied = payable.ApplyPayment(paidSoFar + request.Amount);
            if (applied.IsFailure)
            {
                return Result<PaymentResponse>.Failure(applied.Error!);
            }

            outstandingAfter = payable.Amount - (paidSoFar + request.Amount);
        }
        else
        {
            var receivable = await _receivables.GetByIdAsync(
                request.ReceivableId!.Value, ct);
            if (receivable is null)
            {
                return Result<PaymentResponse>.Failure(Errors.NotFound("Receivable"));
            }

            var paidSoFar = await PaymentHelpers.SumPaymentsForReceivableAsync(
                _payments, receivable.Id, ct);
            if (request.Amount > receivable.Amount - paidSoFar)
            {
                return Result<PaymentResponse>.Failure(Errors.Validation(
                    $"Payment {request.Amount} exceeds the outstanding amount " +
                    $"{receivable.Amount - paidSoFar} on this receivable."));
            }

            var payment = created.Value!;
            _payments.Add(payment);

            var applied = receivable.ApplyPayment(paidSoFar + request.Amount);
            if (applied.IsFailure)
            {
                return Result<PaymentResponse>.Failure(applied.Error!);
            }

            outstandingAfter = receivable.Amount - (paidSoFar + request.Amount);
        }

        await _outbox.AddAsync("Payment", created.Value!.Id, nameof(PaymentRecorded),
            new PaymentRecorded(_tenant.TenantId, created.Value!.Id, request.PayableId,
                request.ReceivableId, request.Amount, request.Method,
                created.Value!.Reference, outstandingAfter,
                DateTimeOffset.UtcNow), ct);

        await _uow.SaveChangesAsync(ct);
        return Result<PaymentResponse>.Success(PaymentResponse.From(created.Value!));
    }
}
