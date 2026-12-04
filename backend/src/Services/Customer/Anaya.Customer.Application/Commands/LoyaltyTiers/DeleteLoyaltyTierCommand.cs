using Anaya.Shared.Kernel;
using Anaya.Customer.Application.Cqrs;
using Anaya.Customer.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Customer.Application.Commands.LoyaltyTiers;

/// <summary>
/// Deletes a tier. No guard is needed: the tier is denormalised text on
/// loyalty accounts, not a foreign key, so deleting a tier cannot break a
/// reference — accounts that already carry the tier name keep it until
/// their next points change recomputes it (which will then clear it if no
/// threshold is met, or move them to another tier).
/// </summary>
public sealed record DeleteLoyaltyTierCommand(Guid LoyaltyTierId) : ICommand;

public sealed class DeleteLoyaltyTierCommandValidator
    : AbstractValidator<DeleteLoyaltyTierCommand>
{
    public DeleteLoyaltyTierCommandValidator()
    {
        RuleFor(x => x.LoyaltyTierId).NotEmpty();
    }
}

public sealed class DeleteLoyaltyTierCommandHandler
    : IRequestHandler<DeleteLoyaltyTierCommand, Result>
{
    private readonly ILoyaltyTierRepository _tiers;
    private readonly IUnitOfWork _uow;

    public DeleteLoyaltyTierCommandHandler(ILoyaltyTierRepository tiers, IUnitOfWork uow)
    {
        _tiers = tiers;
        _uow = uow;
    }

    public async Task<Result> Handle(DeleteLoyaltyTierCommand cmd, CancellationToken ct)
    {
        var tier = await _tiers.GetByIdAsync(cmd.LoyaltyTierId, ct);
        if (tier is null)
        {
            return Result.Failure(Errors.NotFound("LoyaltyTier"));
        }

        _tiers.Remove(tier);
        await _uow.SaveChangesAsync(ct);
        return Result.Success();
    }
}
