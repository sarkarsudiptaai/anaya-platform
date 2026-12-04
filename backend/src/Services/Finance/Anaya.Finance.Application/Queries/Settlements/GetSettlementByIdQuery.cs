using Anaya.Finance.Application.Cqrs;
using Anaya.Finance.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Finance.Application.Queries.Settlements;

public sealed record GetSettlementByIdQuery(Guid SettlementId) : IQuery<SettlementResponse>;

public sealed class GetSettlementByIdQueryValidator
    : AbstractValidator<GetSettlementByIdQuery>
{
    public GetSettlementByIdQueryValidator()
    {
        RuleFor(x => x.SettlementId).NotEmpty();
    }
}

public sealed class GetSettlementByIdQueryHandler
    : IRequestHandler<GetSettlementByIdQuery, Result<SettlementResponse>>
{
    private readonly ISettlementRepository _settlements;

    public GetSettlementByIdQueryHandler(ISettlementRepository settlements)
    {
        _settlements = settlements;
    }

    public async Task<Result<SettlementResponse>> Handle(GetSettlementByIdQuery query,
        CancellationToken ct)
    {
        var settlement = await _settlements.GetByIdAsync(query.SettlementId, ct);
        if (settlement is null)
        {
            return Result<SettlementResponse>.Failure(Errors.NotFound("Settlement"));
        }

        return Result<SettlementResponse>.Success(SettlementResponse.From(settlement));
    }
}
