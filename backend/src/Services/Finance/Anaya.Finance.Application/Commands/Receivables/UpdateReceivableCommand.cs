using Anaya.Finance.Application.Cqrs;
using Anaya.Finance.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Finance.Application.Commands.Receivables;

/// <summary>
/// Updates an OPEN receivable's amount and due date. Once a payment has
/// landed (PARTIAL/PAID/OVERDUE) the amount is frozen — changing it would
/// corrupt the outstanding amount.
/// </summary>
public sealed record UpdateReceivableCommand(Guid ReceivableId,
    UpdateReceivableRequest Request) : ICommand<ReceivableResponse>;

public sealed class UpdateReceivableCommandValidator
    : AbstractValidator<UpdateReceivableCommand>
{
    public UpdateReceivableCommandValidator()
    {
        RuleFor(x => x.ReceivableId).NotEmpty();
        RuleFor(x => x.Request.Amount).GreaterThan(0);
        RuleFor(x => x.Request.DueDate).NotEqual(default(DateOnly));
    }
}

public sealed class UpdateReceivableCommandHandler
    : IRequestHandler<UpdateReceivableCommand, Result<ReceivableResponse>>
{
    private readonly IReceivableRepository _receivables;
    private readonly IUnitOfWork _uow;

    public UpdateReceivableCommandHandler(IReceivableRepository receivables, IUnitOfWork uow)
    {
        _receivables = receivables;
        _uow = uow;
    }

    public async Task<Result<ReceivableResponse>> Handle(UpdateReceivableCommand cmd,
        CancellationToken ct)
    {
        var receivable = await _receivables.GetByIdAsync(cmd.ReceivableId, ct);
        if (receivable is null)
        {
            return Result<ReceivableResponse>.Failure(Errors.NotFound("Receivable"));
        }

        var updated = receivable.Update(cmd.Request.Amount, cmd.Request.DueDate);
        if (updated.IsFailure)
        {
            return Result<ReceivableResponse>.Failure(updated.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result<ReceivableResponse>.Success(ReceivableResponse.From(receivable));
    }
}
