using Anaya.Finance.Application.Cqrs;
using Anaya.Finance.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Finance.Application.Commands.Settlements;

/// <summary>
/// Marks a COMPLETED settlement reconciled, once the run has been matched
/// against the bank statement. No outbox event.
/// </summary>
public sealed record ReconcileSettlementCommand(Guid SettlementId)
    : ICommand<SettlementResponse>;

public sealed class ReconcileSettlementCommandValidator
    : AbstractValidator<ReconcileSettlementCommand>
{
    public ReconcileSettlementCommandValidator()
    {
        RuleFor(x => x.SettlementId).NotEmpty();
    }
}

public sealed class ReconcileSettlementCommandHandler
    : IRequestHandler<ReconcileSettlementCommand, Result<SettlementResponse>>
{
    private readonly ISettlementRepository _settlements;
    private readonly IUnitOfWork _uow;

    public ReconcileSettlementCommandHandler(ISettlementRepository settlements,
        IUnitOfWork uow)
    {
        _settlements = settlements;
        _uow = uow;
    }

    public async Task<Result<SettlementResponse>> Handle(ReconcileSettlementCommand cmd,
        CancellationToken ct)
    {
        var settlement = await _settlements.GetByIdAsync(cmd.SettlementId, ct);
        if (settlement is null)
        {
            return Result<SettlementResponse>.Failure(Errors.NotFound("Settlement"));
        }

        var reconciled = settlement.MarkReconciled();
        if (reconciled.IsFailure)
        {
            return Result<SettlementResponse>.Failure(reconciled.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result<SettlementResponse>.Success(SettlementResponse.From(settlement));
    }
}
