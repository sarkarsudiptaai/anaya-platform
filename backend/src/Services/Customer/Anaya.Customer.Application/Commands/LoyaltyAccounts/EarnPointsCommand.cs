using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using Anaya.Customer.Application.Cqrs;
using Anaya.Customer.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Customer.Application.Commands.LoyaltyAccounts;

/// <summary>
/// Earns points on a loyalty account: adds the points and records an EARN
/// transaction in the same unit of work, so the balance and its history can
/// never disagree. The customer must be ACTIVE. Points are earned through
/// this API by the till/POS, which passes the points to earn — the earn
/// rule (points per rupee, tier multiplier) is the caller's, not this
/// service's: the DDL carries multipliers on tiers but no earn formula, so
/// no consumer and no formula are invented here. After the balance changes
/// the tier is recomputed from the thresholds; a tier change emits
/// <c>LoyaltyTierChanged</c> alongside <c>LoyaltyPointsEarned</c>.
/// </summary>
public sealed record EarnPointsCommand(Guid LoyaltyAccountId, EarnPointsRequest Request)
    : ICommand<LoyaltyAccountResponse>;

public sealed class EarnPointsCommandValidator : AbstractValidator<EarnPointsCommand>
{
    public EarnPointsCommandValidator()
    {
        RuleFor(x => x.LoyaltyAccountId).NotEmpty();
        RuleFor(x => x.Request.Points).GreaterThan(0);
        RuleFor(x => x.Request.SaleId).NotEmpty().When(x => x.Request.SaleId.HasValue);
    }
}

public sealed class EarnPointsCommandHandler
    : IRequestHandler<EarnPointsCommand, Result<LoyaltyAccountResponse>>
{
    private readonly ILoyaltyAccountRepository _accounts;
    private readonly ILoyaltyTransactionRepository _transactions;
    private readonly ILoyaltyTierRepository _tiers;
    private readonly ICustomerRepository _customers;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public EarnPointsCommandHandler(ILoyaltyAccountRepository accounts,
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

    public async Task<Result<LoyaltyAccountResponse>> Handle(EarnPointsCommand cmd,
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
                "Points cannot be earned for an INACTIVE customer."));
        }

        var oldTier = account.Tier;
        var earned = account.EarnPoints(cmd.Request.Points);
        if (earned.IsFailure)
        {
            return Result<LoyaltyAccountResponse>.Failure(earned.Error!);
        }

        var txn = Domain.LoyaltyTransaction.Create(account.Id, cmd.Request.SaleId,
            cmd.Request.Points, Domain.LoyaltyTransaction.Earn);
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

        await _outbox.AddAsync("LoyaltyAccount", account.Id, nameof(LoyaltyPointsEarned),
            new LoyaltyPointsEarned(_tenant.TenantId, account.CustomerId, account.Id,
                cmd.Request.SaleId, cmd.Request.Points, account.PointsBalance,
                DateTimeOffset.UtcNow), ct);

        await _uow.SaveChangesAsync(ct);
        return Result<LoyaltyAccountResponse>.Success(LoyaltyAccountResponse.From(account));
    }
}
