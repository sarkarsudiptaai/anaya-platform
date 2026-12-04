using Anaya.Shared.Kernel;
using Anaya.Customer.Application.Cqrs;
using Anaya.Customer.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Customer.Application.Queries.LoyaltyTiers;

public sealed record GetLoyaltyTierByIdQuery(Guid LoyaltyTierId) : IQuery<LoyaltyTierResponse>;

public sealed class GetLoyaltyTierByIdQueryValidator : AbstractValidator<GetLoyaltyTierByIdQuery>
{
    public GetLoyaltyTierByIdQueryValidator()
    {
        RuleFor(x => x.LoyaltyTierId).NotEmpty();
    }
}

public sealed class GetLoyaltyTierByIdQueryHandler
    : IRequestHandler<GetLoyaltyTierByIdQuery, Result<LoyaltyTierResponse>>
{
    private readonly ILoyaltyTierRepository _tiers;

    public GetLoyaltyTierByIdQueryHandler(ILoyaltyTierRepository tiers)
    {
        _tiers = tiers;
    }

    public async Task<Result<LoyaltyTierResponse>> Handle(GetLoyaltyTierByIdQuery query,
        CancellationToken ct)
    {
        var tier = await _tiers.GetByIdAsync(query.LoyaltyTierId, ct);
        if (tier is null)
        {
            return Result<LoyaltyTierResponse>.Failure(Errors.NotFound("LoyaltyTier"));
        }

        return Result<LoyaltyTierResponse>.Success(LoyaltyTierResponse.From(tier));
    }
}
