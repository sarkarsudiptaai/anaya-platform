using Anaya.Shared.Kernel;
using Anaya.Customer.Application.Cqrs;
using Anaya.Customer.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Customer.Application.Commands.LoyaltyTiers;

/// <summary>
/// Updates a tier's name, threshold or multiplier. Changing a threshold
/// does NOT retroactively re-tier accounts — tiers are recomputed on the
/// next points change (see LoyaltyHelpers), so a threshold change only
/// affects future postings. No outbox event: tiers are programme
/// configuration.
/// </summary>
public sealed record UpdateLoyaltyTierCommand(Guid LoyaltyTierId,
    UpdateLoyaltyTierRequest Request) : ICommand<LoyaltyTierResponse>;

public sealed class UpdateLoyaltyTierCommandValidator
    : AbstractValidator<UpdateLoyaltyTierCommand>
{
    public UpdateLoyaltyTierCommandValidator()
    {
        RuleFor(x => x.LoyaltyTierId).NotEmpty();
        RuleFor(x => x.Request.Name).NotEmpty().MaximumLength(64);
        RuleFor(x => x.Request.MinPoints).GreaterThanOrEqualTo(0);
        RuleFor(x => x.Request.Multiplier).GreaterThan(0).LessThanOrEqualTo(9.99m);
    }
}

public sealed class UpdateLoyaltyTierCommandHandler
    : IRequestHandler<UpdateLoyaltyTierCommand, Result<LoyaltyTierResponse>>
{
    private readonly ILoyaltyTierRepository _tiers;
    private readonly IUnitOfWork _uow;

    public UpdateLoyaltyTierCommandHandler(ILoyaltyTierRepository tiers, IUnitOfWork uow)
    {
        _tiers = tiers;
        _uow = uow;
    }

    public async Task<Result<LoyaltyTierResponse>> Handle(UpdateLoyaltyTierCommand cmd,
        CancellationToken ct)
    {
        var tier = await _tiers.GetByIdAsync(cmd.LoyaltyTierId, ct);
        if (tier is null)
        {
            return Result<LoyaltyTierResponse>.Failure(Errors.NotFound("LoyaltyTier"));
        }

        var updated = tier.Update(cmd.Request.Name, cmd.Request.MinPoints,
            cmd.Request.Multiplier);
        if (updated.IsFailure)
        {
            return Result<LoyaltyTierResponse>.Failure(updated.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result<LoyaltyTierResponse>.Success(LoyaltyTierResponse.From(tier));
    }
}
