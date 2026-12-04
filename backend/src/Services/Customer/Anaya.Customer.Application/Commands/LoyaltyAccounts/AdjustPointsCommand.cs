using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using Anaya.Customer.Application.Cqrs;
using Anaya.Customer.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Customer.Application.Commands.LoyaltyAccounts;

/// <summary>
/// Applies a signed points adjustment (a correction, or a goodwill credit):
/// adds the delta and records an ADJUST transaction in the same unit of
/// work. The delta must not be zero and the balance never goes below zero.
/// The customer must be ACTIVE. After the balance changes the tier is
/// recomputed from the thresholds; a tier change emits
/// <c>LoyaltyTierChanged</c> alongside <c>LoyaltyPointsAdjusted</c>.
/// </summary>
public sealed record AdjustPointsCommand(Guid LoyaltyAccountId, AdjustPointsRequest Request)
    : ICommand<LoyaltyAccountResponse>;

public sealed class AdjustPointsCommandValidator : AbstractValidator<AdjustPointsCommand>
{
    public AdjustPointsCommandValidator()
    {
        RuleFor(x => x.LoyaltyAccountId).NotEmpty();
        RuleFor(x => x.Request.PointsDelta).NotEqual(0);
        RuleFor(x => x.Request.SaleId).NotEmpty().When(x => x.Request.SaleId.HasValue);
    }
}

public sealed class AdjustPointsCommandHandler
    : IRequestHandler<AdjustPointsCommand, Result<LoyaltyAccountResponse>>
{
    private readonly ILoyaltyAccountRepository _accounts;
    private readonly ILoyaltyTransactionRepository _transactions;
    private readonly ILoyaltyTierRepository _tiers;
    private readonly ICustomerRepository _customers;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public AdjustPointsCommandHandler(ILoyaltyAccountRepository accounts,
        ILoyaltyTransactionRepository transactions, ILoyaltyTierRepository tiers,
        ICustomerRepository customers, IUnitOfWork uow, IOutboxWriter outbox,
        ITenantProvider tenant)
    {
        _accounts = accounts;
        _transactions = transactions;
        _tiers = tiers;
        _customers = customers;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<LoyaltyAccountResponse>> Handle(AdjustPointsCommand cmd,
        CancellationToken ct)
    {
        var account = await _accounts.GetByIdAsync(cmd.LoyaltyAccountId, ct);
        if (account is null)
        {
            return Result<LoyaltyAccountResponse>.Failure(Errors.NotFound("LoyaltyAccount"));
        }

        var customer = await _customers.GetByIdAsync(account.CustomerId, ct);
        if (customer is null)
        {
            return Result<LoyaltyAccountResponse>.Failure(Errors.NotFound("Customer"));
        }

        if (customer.Status != Domain.Customer.Active)
        {
            return Result<LoyaltyAccountResponse>.Failure(Errors.Validation(
                "Points cannot be adjusted for an INACTIVE customer."));
        }

        var oldTier = account.Tier;
        var adjusted = account.AdjustPoints(cmd.Request.PointsDelta);
        if (adjusted.IsFailure)
        {
            return Result<LoyaltyAccountResponse>.Failure(adjusted.Error!);
        }

        var txn = Domain.LoyaltyTransaction.Create(account.Id, cmd.Request.SaleId,
            cmd.Request.PointsDelta, Domain.LoyaltyTransaction.Adjust);
        if (txn.IsFailure)
        {
            return Result<LoyaltyAccountResponse>.Failure(txn.Error!);
        }

        _transactions.Add(txn.Value!);

        var newTier = await LoyaltyHelpers.RecalculateTierAsync(_tiers,
            account.PointsBalance, ct);
        if (newTier != oldTier)
        {
            account.SetTier(newTier);
            await _outbox.AddAsync("LoyaltyAccount", account.Id, nameof(LoyaltyTierChanged),
                new LoyaltyTierChanged(_tenant.TenantId, account.CustomerId, account.Id,
                    oldTier, newTier, account.PointsBalance, DateTimeOffset.UtcNow), ct);
        }

        await _outbox.AddAsync("LoyaltyAccount", account.Id, nameof(LoyaltyPointsAdjusted),
            new LoyaltyPointsAdjusted(_tenant.TenantId, account.CustomerId, account.Id,
                cmd.Request.SaleId, cmd.Request.PointsDelta, account.PointsBalance,
                DateTimeOffset.UtcNow), ct);

        await _uow.SaveChangesAsync(ct);
        return Result<LoyaltyAccountResponse>.Success(LoyaltyAccountResponse.From(account));
    }
}
