using Anaya.Shared.Kernel;
using Anaya.Returns.Application.Commands.Returns;
using Anaya.Returns.Application.Cqrs;
using Anaya.Returns.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Returns.Application.Commands.Refunds;

/// <summary>
/// Creates a PENDING refund for a return — money back to the customer, held
/// for approval before it is processed (anomaly A03 refund fraud). The return
/// must be UNDER_INSPECTION with at least one inspection recorded: no refund
/// without an inspection, and no refund after the return has taken its
/// outcome. The amount is capped against the returned value the caller
/// declares for the refund (taken from the source sale/order — this service
/// carries no prices, so the caller supplies the value and the service
/// enforces the cap, cumulatively across every non-FAILED refund on the
/// return). A refund is created PENDING; approval and processing are separate
/// commands. No outbox event: the money moves at processing, not at creation.
/// </summary>
public sealed record CreateRefundCommand(Guid ReturnId, CreateRefundRequest Request)
    : ICommand<RefundResponse>;

public sealed class CreateRefundCommandValidator : AbstractValidator<CreateRefundCommand>
{
    public CreateRefundCommandValidator()
    {
        RuleFor(x => x.ReturnId).NotEmpty();
        RuleFor(x => x.Request.Amount).GreaterThan(0);
        RuleFor(x => x.Request.Method).Must(m => m is Domain.Refund.Cash
                or Domain.Refund.Upi or Domain.Refund.Card or Domain.Refund.Bank)
            .WithMessage("Method must be CASH, UPI, CARD or BANK.");
        RuleFor(x => x.Request.ReturnedValue).GreaterThan(0);
        RuleFor(x => x.Request.Amount).LessThanOrEqualTo(x => x.Request.ReturnedValue)
            .WithMessage("Amount cannot exceed the returned value.");
    }
}

public sealed class CreateRefundCommandHandler
    : IRequestHandler<CreateRefundCommand, Result<RefundResponse>>
{
    private readonly IReturnRepository _returns;
    private readonly IInspectionRepository _inspections;
    private readonly IRefundRepository _refunds;
    private readonly IUnitOfWork _uow;

    public CreateRefundCommandHandler(IReturnRepository returns,
        IInspectionRepository inspections, IRefundRepository refunds, IUnitOfWork uow)
    {
        _returns = returns;
        _inspections = inspections;
        _refunds = refunds;
        _uow = uow;
    }

    public async Task<Result<RefundResponse>> Handle(CreateRefundCommand cmd,
        CancellationToken ct)
    {
        var ret = await _returns.GetByIdAsync(cmd.ReturnId, ct);
        if (ret is null)
        {
            return Result<RefundResponse>.Failure(Errors.NotFound("Return"));
        }

        if (ret.Status != Domain.Return.UnderInspection)
        {
            return Result<RefundResponse>.Failure(Errors.Validation(
                $"Refunds can only be created while the return is UNDER_INSPECTION " +
                $"(current status: {ret.Status})."));
        }

        if (!await _inspections.ExistsAsync(i => i.ReturnId == cmd.ReturnId, ct))
        {
            return Result<RefundResponse>.Failure(Errors.Validation(
                "A refund cannot be created before the return has been inspected."));
        }

        // The cap is cumulative: every non-FAILED refund on the return counts
        // against the returned value declared for this refund.
        var existing = await ReturnHelpers.ListAllRefundsAsync(_refunds, cmd.ReturnId, ct);
        var alreadyRefunded = existing
            .Where(r => r.Status != Domain.Refund.Failed)
            .Sum(r => r.Amount);
        if (alreadyRefunded + cmd.Request.Amount > cmd.Request.ReturnedValue)
        {
            return Result<RefundResponse>.Failure(Errors.Validation(
                $"Refunds on this return already total {alreadyRefunded}; a further " +
                $"{cmd.Request.Amount} would exceed the returned value " +
                $"{cmd.Request.ReturnedValue}."));
        }

        var created = Domain.Refund.Create(cmd.ReturnId, cmd.Request.Amount,
            cmd.Request.Method);
        if (created.IsFailure)
        {
            return Result<RefundResponse>.Failure(created.Error!);
        }

        var refund = created.Value!;
        _refunds.Add(refund);
        await _uow.SaveChangesAsync(ct);
        return Result<RefundResponse>.Success(RefundResponse.From(refund));
    }
}
