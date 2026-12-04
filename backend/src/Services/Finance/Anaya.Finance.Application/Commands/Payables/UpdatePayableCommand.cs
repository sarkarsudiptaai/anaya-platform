using Anaya.Finance.Application.Cqrs;
using Anaya.Finance.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Finance.Application.Commands.Payables;

/// <summary>
/// Updates an OPEN payable's amount and due date. Once a payment has
/// landed (PARTIAL/PAID/OVERDUE) the amount is frozen — changing it would
/// corrupt the outstanding amount.
/// </summary>
public sealed record UpdatePayableCommand(Guid PayableId, UpdatePayableRequest Request)
    : ICommand<PayableResponse>;

public sealed class UpdatePayableCommandValidator : AbstractValidator<UpdatePayableCommand>
{
    public UpdatePayableCommandValidator()
    {
        RuleFor(x => x.PayableId).NotEmpty();
        RuleFor(x => x.Request.Amount).GreaterThan(0);
        RuleFor(x => x.Request.DueDate).NotEqual(default(DateOnly));
    }
}

public sealed class UpdatePayableCommandHandler
    : IRequestHandler<UpdatePayableCommand, Result<PayableResponse>>
{
    private readonly IPayableRepository _payables;
    private readonly IUnitOfWork _uow;

    public UpdatePayableCommandHandler(IPayableRepository payables, IUnitOfWork uow)
    {
        _payables = payables;
        _uow = uow;
    }

    public async Task<Result<PayableResponse>> Handle(UpdatePayableCommand cmd,
        CancellationToken ct)
    {
        var payable = await _payables.GetByIdAsync(cmd.PayableId, ct);
        if (payable is null)
        {
            return Result<PayableResponse>.Failure(Errors.NotFound("Payable"));
        }

        var updated = payable.Update(cmd.Request.Amount, cmd.Request.DueDate);
        if (updated.IsFailure)
        {
            return Result<PayableResponse>.Failure(updated.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result<PayableResponse>.Success(PayableResponse.From(payable));
    }
}
