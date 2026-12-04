using Anaya.Finance.Application.Cqrs;
using Anaya.Finance.Application.Repositories;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Finance.Application.Commands.Settlements;

/// <summary>
/// Completes a DRAFT settlement run. The DDL gives a settlement no line
/// items, so this is a recorded decision by the operator, not a computed
/// proof that every item was fully paid — that check belongs to the caller
/// that assembled the run. Emits <c>SettlementCompleted</c>.
/// </summary>
public sealed record CompleteSettlementCommand(Guid SettlementId)
    : ICommand<SettlementResponse>;

public sealed class CompleteSettlementCommandValidator
    : AbstractValidator<CompleteSettlementCommand>
{
    public CompleteSettlementCommandValidator()
    {
        RuleFor(x => x.SettlementId).NotEmpty();
    }
}

public sealed class CompleteSettlementCommandHandler
    : IRequestHandler<CompleteSettlementCommand, Result<SettlementResponse>>
{
    private readonly ISettlementRepository _settlements;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public CompleteSettlementCommandHandler(ISettlementRepository settlements,
        IUnitOfWork uow, IOutboxWriter outbox, ITenantProvider tenant)
    {
        _settlements = settlements;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<SettlementResponse>> Handle(CompleteSettlementCommand cmd,
        CancellationToken ct)
    {
        var settlement = await _settlements.GetByIdAsync(cmd.SettlementId, ct);
        if (settlement is null)
        {
            return Result<SettlementResponse>.Failure(Errors.NotFound("Settlement"));
        }

        var completed = settlement.Complete();
        if (completed.IsFailure)
        {
            return Result<SettlementResponse>.Failure(completed.Error!);
        }

        await _outbox.AddAsync("Settlement", settlement.Id, nameof(SettlementCompleted),
            new SettlementCompleted(_tenant.TenantId, settlement.Id,
                settlement.SettlementDate, settlement.Method, settlement.Amount,
                DateTimeOffset.UtcNow), ct);

        await _uow.SaveChangesAsync(ct);
        return Result<SettlementResponse>.Success(SettlementResponse.From(settlement));
    }
}
