using Anaya.Customer.Application.Cqrs;
using Anaya.Customer.Application.Services;
using Anaya.Shared.Kernel;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Customer.Application;

/// <summary>
/// Slice A: storefront loyalty redeem (removes the C7
/// LOYALTY_REDEEM_DEFERRED 422). Quote is read-only; redeem posts through
/// the same LoyaltyPostingService as POS (balance-checked fail-closed,
/// lots consumed FIFO, Version token + idempotency key guard
/// double-spend). Discount = points × Loyalty:PointValueRupees (config,
/// default ₹0.25) — Orders caps points so the order total never goes
/// negative. Reverse is the compensation when order placement fails
/// after redeem. All routes are pinned to the customer JWT identity.
/// </summary>
public sealed record StorefrontLoyaltyQuoteRequest(int Points);
public sealed record StorefrontLoyaltyRedeemRequest(int Points, Guid OrderId,
    string? IdempotencyKey);
public sealed record StorefrontLoyaltyQuoteResponse(int Points,
    decimal PointValueRupees, decimal Discount, int PointsBalance,
    bool Valid, string? Reason);
public sealed record StorefrontLoyaltyRedeemResponse(int PointsRedeemed,
    decimal Discount, int PointsBalance, bool IdempotentReplay);

public sealed record QuoteStorefrontLoyaltyCommand(Guid CustomerId, int Points)
    : ICommand<StorefrontLoyaltyQuoteResponse>;
public sealed record RedeemStorefrontLoyaltyCommand(Guid CustomerId,
    StorefrontLoyaltyRedeemRequest Request)
    : ICommand<StorefrontLoyaltyRedeemResponse>;
public sealed record ReverseStorefrontLoyaltyCommand(Guid CustomerId,
    StorefrontLoyaltyRedeemRequest Request)
    : ICommand<StorefrontLoyaltyRedeemResponse>;

public sealed class QuoteStorefrontLoyaltyCommandHandler(
    ICustomerDbContext db, LoyaltyOptions options)
    : IRequestHandler<QuoteStorefrontLoyaltyCommand,
        Result<StorefrontLoyaltyQuoteResponse>>
{
    public async Task<Result<StorefrontLoyaltyQuoteResponse>> Handle(
        QuoteStorefrontLoyaltyCommand cmd, CancellationToken ct)
    {
        var account = await db.LoyaltyAccounts.AsNoTracking()
            .FirstOrDefaultAsync(a => a.CustomerId == cmd.CustomerId, ct);
        var balance = account?.PointsBalance ?? 0;
        var value = options.PointValueRupees;
        var valid = cmd.Points > 0 && value > 0 && cmd.Points <= balance;
        var reason = valid ? null
            : cmd.Points <= 0 ? "Points must be > 0."
            : value <= 0 ? "Point value is not configured."
            : $"Only {balance} points available.";
        return Result<StorefrontLoyaltyQuoteResponse>.Success(
            new StorefrontLoyaltyQuoteResponse(cmd.Points, value,
                valid ? Math.Round(cmd.Points * value, 2) : 0m,
                balance, valid, reason));
    }
}

public sealed class RedeemStorefrontLoyaltyCommandHandler(
    ICustomerDbContext db, LoyaltyPostingService posting,
    LoyaltyOptions options)
    : IRequestHandler<RedeemStorefrontLoyaltyCommand,
        Result<StorefrontLoyaltyRedeemResponse>>
{
    public async Task<Result<StorefrontLoyaltyRedeemResponse>> Handle(
        RedeemStorefrontLoyaltyCommand cmd, CancellationToken ct)
    {
        var r = cmd.Request;
        if (r.Points <= 0 || r.OrderId == Guid.Empty
            || string.IsNullOrWhiteSpace(r.IdempotencyKey))
            return Result<StorefrontLoyaltyRedeemResponse>.Failure(
                Errors.Validation(
                    "points > 0, orderId and idempotencyKey are required."));
        if (options.PointValueRupees <= 0)
            return Result<StorefrontLoyaltyRedeemResponse>.Failure(
                Errors.Validation("Point value is not configured."));
        var customer = await db.Customers
            .FirstOrDefaultAsync(c => c.Id == cmd.CustomerId, ct);
        if (customer is null || customer.Status != Domain.Customer.Active)
            return Result<StorefrontLoyaltyRedeemResponse>.Failure(
                Errors.Validation("Customer is not ACTIVE."));
        var account = await db.LoyaltyAccounts
            .FirstOrDefaultAsync(a => a.CustomerId == cmd.CustomerId, ct);
        if (account is null)
            return Result<StorefrontLoyaltyRedeemResponse>.Failure(
                Errors.Validation("No loyalty account; no points to redeem."));
        var posted = await posting.RedeemAsync(customer, account, r.Points,
            r.OrderId, $"storefront:{r.IdempotencyKey.Trim()}",
            $"Storefront order {r.OrderId}", ct);
        if (posted.IsFailure)
            return Result<StorefrontLoyaltyRedeemResponse>.Failure(posted.Error!);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Result<StorefrontLoyaltyRedeemResponse>.Failure(
                Errors.Conflict(
                    "Loyalty account changed concurrently; retry."));
        }
        return Result<StorefrontLoyaltyRedeemResponse>.Success(
            new StorefrontLoyaltyRedeemResponse(r.Points,
                Math.Round(r.Points * options.PointValueRupees, 2),
                account.PointsBalance, posted.Value!.Replayed));
    }
}

public sealed class ReverseStorefrontLoyaltyCommandHandler(
    ICustomerDbContext db, LoyaltyPostingService posting,
    LoyaltyOptions options)
    : IRequestHandler<ReverseStorefrontLoyaltyCommand,
        Result<StorefrontLoyaltyRedeemResponse>>
{
    public async Task<Result<StorefrontLoyaltyRedeemResponse>> Handle(
        ReverseStorefrontLoyaltyCommand cmd, CancellationToken ct)
    {
        var r = cmd.Request;
        if (r.Points <= 0 || string.IsNullOrWhiteSpace(r.IdempotencyKey))
            return Result<StorefrontLoyaltyRedeemResponse>.Failure(
                Errors.Validation("points > 0 and idempotencyKey are required."));
        var customer = await db.Customers
            .FirstOrDefaultAsync(c => c.Id == cmd.CustomerId, ct);
        var account = await db.LoyaltyAccounts
            .FirstOrDefaultAsync(a => a.CustomerId == cmd.CustomerId, ct);
        if (customer is null || account is null)
            return Result<StorefrontLoyaltyRedeemResponse>.Success(
                new StorefrontLoyaltyRedeemResponse(0, 0m, 0, true));
        var posted = await posting.RedeemReversalAsync(customer, account,
            r.Points, r.OrderId, $"storefront-reverse:{r.IdempotencyKey.Trim()}",
            $"Storefront order {r.OrderId} placement failed; points restored.",
            ct);
        if (posted.IsFailure)
            return Result<StorefrontLoyaltyRedeemResponse>.Failure(posted.Error!);
        await db.SaveChangesAsync(ct);
        return Result<StorefrontLoyaltyRedeemResponse>.Success(
            new StorefrontLoyaltyRedeemResponse(r.Points,
                Math.Round(r.Points * options.PointValueRupees, 2),
                account.PointsBalance, posted.Value!.Replayed));
    }
}
