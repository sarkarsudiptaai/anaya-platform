using Anaya.Finance.Application.Cqrs;
using Anaya.Finance.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Finance.Application.Commands.Settlements;

/// <summary>
/// Creates a DRAFT settlement run. The amount is recorded as entered —
/// the DDL gives a settlement no line items, so nothing here can prove the
/// run's items were fully paid; completion is a recorded decision (see
/// CompleteSettlement).
/// </summary>
public sealed record CreateSettlementCommand(CreateSettlementRequest Request)
    : ICommand<SettlementResponse>;

public sealed class CreateSettlementCommandValidator
    : AbstractValidator<CreateSettlementCommand>
{
    public CreateSettlementCommandValidator()
    {
        RuleFor(x => x.Request.SettlementDate).NotEqual(default(DateOnly));
        RuleFor(x => x.Request.Method).NotEmpty().MaximumLength(64);
        RuleFor(x => x.Request.Amount).GreaterThan(0);
    }
}

public sealed class CreateSettlementCommandHandler
    : IRequestHandler<CreateSettlementCommand, Result<SettlementResponse>>
{
    private readonly ISettlementRepository _settlements;
    private readonly IUnitOfWork _uow;

    public CreateSettlementCommandHandler(ISettlementRepository settlements, IUnitOfWork uow)
    {
        _settlements = settlements;
        _uow = uow;
    }

    public async Task<Result<SettlementResponse>> Handle(CreateSettlementCommand cmd,
        CancellationToken ct)
    {
        var request = cmd.Request;

        var created = Domain.Settlement.Create(request.SettlementDate, request.Method,
            request.Amount);
        if (created.IsFailure)
        {
            return Result<SettlementResponse>.Failure(created.Error!);
        }

        var settlement = created.Value!;
        _settlements.Add(settlement);
        await _uow.SaveChangesAsync(ct);
        return Result<SettlementResponse>.Success(SettlementResponse.From(settlement));
    }
}
