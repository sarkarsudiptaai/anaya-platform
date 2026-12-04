using Anaya.Shared.Kernel;
using Anaya.Customer.Application.Cqrs;
using Anaya.Customer.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Customer.Application.Commands.LoyaltyTiers;

/// <summary>
/// Creates a loyalty tier (a points threshold and earn multiplier). Tier
/// names, minimum points and multipliers are TO CONFIRM at the Phase 5
/// freeze (M01) — this command only enforces the DDL shapes. The DDL puts
/// no UNIQUE on tiers, so no duplicate check is made here. No outbox event:
/// tiers are programme configuration, and no other service consumes them.
/// </summary>
public sealed record CreateLoyaltyTierCommand(CreateLoyaltyTierRequest Request)
    : ICommand<LoyaltyTierResponse>;

public sealed class CreateLoyaltyTierCommandValidator
    : AbstractValidator<CreateLoyaltyTierCommand>
{
    public CreateLoyaltyTierCommandValidator()
    {
        RuleFor(x => x.Request.Name).NotEmpty().MaximumLength(64);
        RuleFor(x => x.Request.MinPoints).GreaterThanOrEqualTo(0);
        RuleFor(x => x.Request.Multiplier).GreaterThan(0).LessThanOrEqualTo(9.99m);
    }
}

public sealed class CreateLoyaltyTierCommandHandler
    : IRequestHandler<CreateLoyaltyTierCommand, Result<LoyaltyTierResponse>>
{
    private readonly ILoyaltyTierRepository _tiers;
    private readonly IUnitOfWork _uow;

    public CreateLoyaltyTierCommandHandler(ILoyaltyTierRepository tiers, IUnitOfWork uow)
    {
        _tiers = tiers;
        _uow = uow;
    }

    public async Task<Result<LoyaltyTierResponse>> Handle(CreateLoyaltyTierCommand cmd,
        CancellationToken ct)
    {
        var created = Domain.LoyaltyTier.Create(cmd.Request.Name, cmd.Request.MinPoints,
            cmd.Request.Multiplier);
        if (created.IsFailure)
        {
            return Result<LoyaltyTierResponse>.Failure(created.Error!);
        }

        var tier = created.Value!;
        _tiers.Add(tier);
        await _uow.SaveChangesAsync(ct);
        return Result<LoyaltyTierResponse>.Success(LoyaltyTierResponse.From(tier));
    }
}
