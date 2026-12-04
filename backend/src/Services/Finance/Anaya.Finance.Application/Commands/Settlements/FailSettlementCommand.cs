using Anaya.Finance.Application.Cqrs;
using Anaya.Finance.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Finance.Application.Commands.Settlements;

/// <summary>Marks a DRAFT settlement run FAILED. No outbox event.</summary>
public sealed record FailSettlementCommand(Guid SettlementId)
    : ICommand<SettlementResponse>;

public sealed class FailSettlementCommandValidator
    : AbstractValidator<FailSettlementCommand>
{
    public FailSettlementCommandValidator()
    {
        RuleFor(x => x.SettlementId).NotEmpty();
    }
}

public sealed class FailSettlementCommandHandler
    : IRequestHandler<FailSettlementCommand, Result<SettlementResponse>>
{
    private readonly ISettlementRepository _settlements;
    private readonly IUnitOfWork _uow;

    public FailSettlementCommandHandler(ISettlementRepository settlements, IUnitOfWork uow)
    {
        _settlements = settlements;
        _uow = uow;
    }

    public async Task<Result<SettlementResponse>> Handle(FailSettlementCommand cmd,
        CancellationToken ct)
    {
        var settlement = await _settlements.GetByIdAsync(cmd.SettlementId, ct);
        if (settlement is null)
        {
            return Result<SettlementResponse>.Failure(Errors.NotFound("Settlement"));
        }

        var failed = settlement.Fail();
        if (failed.IsFailure)
        {
            return Result<SettlementResponse>.Failure(failed.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result<SettlementResponse>.Success(SettlementResponse.From(settlement));
    }
}
