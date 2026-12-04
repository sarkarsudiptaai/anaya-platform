using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using Anaya.Customer.Application.Cqrs;
using Anaya.Customer.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Customer.Application.Commands.LoyaltyAccounts;

/// <summary>
/// Redeems points from a loyalty account: subtracts the points and records
/// a REDEEM transaction (negative delta) in the same unit of work. The
/// balance never goes below zero — a redemption larger than the balance
/// fails with 400 and nothing is written. The customer must be ACTIVE.
/// After the balance changes the tier is recomputed from the thresholds; a
/// tier change emits <c>LoyaltyTierChanged</c> alongside
/// <c>LoyaltyPointsRedeemed</c>.
/// </summary>
public sealed record RedeemPointsCommand(Guid LoyaltyAccountId, RedeemPointsRequest Request)
    : ICommand<LoyaltyAccountResponse>;

public sealed class RedeemPointsCommandValidator : AbstractValidator<RedeemPointsCommand>
{
    public RedeemPointsCommandValidator()
    {
        RuleFor(x => x.LoyaltyAccountId).NotEmpty();
        RuleFor(x => x.Request.Points).GreaterThan(0);
        RuleFor(x => x.Request.SaleId).NotEmpty().When(x => x.Request.SaleId.HasValue);
    }
}

public sealed class RedeemPointsCommandHandler
    : IRequestHandler<RedeemPointsCommand, Result<LoyaltyAccountResponse>>
{
    private readonly ILoyaltyAccountRepository _accounts;
    private readonly ILoyaltyTransactionRepository _transactions;
    private readonly ILoyaltyTierRepository _tiers;
    private readonly ICustomerRepository _customers;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public RedeemPointsCommandHandler(ILoyaltyAccountRepository accounts,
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

    public async Task<Result<LoyaltyAccountResponse>> Handle(RedeemPointsCommand cmd,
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
                "Points cannot be redeemed for an INACTIVE customer."));
        }

        var oldTier = account.Tier;
        var redeemed = account.RedeemPoints(cmd.Request.Points);
        if (redeemed.IsFailure)
        {
            return Result<LoyaltyAccountResponse>.Failure(redeemed.Error!);
        }

        var txn = Domain.LoyaltyTransaction.Create(account.Id, cmd.Request.SaleId,
            -cmd.Request.Points, Domain.LoyaltyTransaction.Redeem);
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

        await _outbox.AddAsync("LoyaltyAccount", account.Id, nameof(LoyaltyPointsRedeemed),
            new LoyaltyPointsRedeemed(_tenant.TenantId, account.CustomerId, account.Id,
                cmd.Request.SaleId, cmd.Request.Points, account.PointsBalance,
                DateTimeOffset.UtcNow), ct);

        await _uow.SaveChangesAsync(ct);
        return Result<LoyaltyAccountResponse>.Success(LoyaltyAccountResponse.From(account));
    }
}
