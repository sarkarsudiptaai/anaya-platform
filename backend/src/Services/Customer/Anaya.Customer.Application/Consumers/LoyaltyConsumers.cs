using Anaya.Customer.Application.Repositories;
using Anaya.Customer.Application.Services;
using Anaya.Customer.Domain;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;

namespace Anaya.Customer.Application.Consumers;

// Slice 10 Part A (S-E13.2/S-E13.3): loyalty consumers. Inbox-idempotent
// (redelivery is a no-op), tenant from the event (worker override), caller
// saves inbox + postings + outbox in one transaction. Fail-closed: a sale
// with no customer earns nothing; an unknown customer nacks for retry
// (quick-create may land after the sale; DLQ is S-E12.1 platform work);
// inactive/erased customers earn nothing and ack.

internal static class ConsumerHelpers
{
    /// <summary>Resolves the live (survivor) customer + account for a
    /// historical transaction whose account may belong to a merged loser.</summary>
    public static async Task<(Domain.Customer Customer, LoyaltyAccount Account)?>
        ResolveAccountAsync(Guid accountId, ILoyaltyAccountRepository accounts,
            LoyaltyPostingService posting, CancellationToken ct)
    {
        var account = await accounts.GetByIdAsync(accountId, ct);
        if (account is null)
        {
            return null;
        }

        var customer = await posting.ResolveCustomerAsync(account.CustomerId, ct);
        if (customer is null)
        {
            return null;
        }

        if (customer.Id != account.CustomerId)
        {
            var survivorAccount = await posting.EnsureAccountAsync(customer, ct);
            if (survivorAccount.IsFailure)
            {
                return null;
            }

            account = survivorAccount.Value!;
        }

        return (customer, account);
    }
}

/// <summary>
/// Earn on PosSaleCompleted, only when the sale carries a CustomerId.
/// Earn base = grand total (tax-exclusive when configured and TaxTotal is
/// present) minus excluded-SKU line amounts; points =
/// floor(base × points-per-rupee × tier multiplier), capped per config.
/// Excluded stores / below-minimum bills / earn disabled record the
/// purchase (segment recency) but earn nothing.
/// </summary>
public sealed class PosSaleCompletedHandler
{
    private readonly IInboxStore _inbox;
    private readonly LoyaltyPostingService _posting;
    private readonly LoyaltyOptions _options;
    private readonly IUnitOfWork _uow;

    public PosSaleCompletedHandler(IInboxStore inbox, LoyaltyPostingService posting,
        LoyaltyOptions options, IUnitOfWork uow)
    {
        _inbox = inbox;
        _posting = posting;
        _options = options;
        _uow = uow;
    }

    public Task<Result> HandleAsync(PosSaleCompleted evt,
        CancellationToken ct = default) =>
        EarnForSaleAsync($"PosSaleCompleted:{evt.SaleId}", evt.TenantId,
            evt.SaleId, evt.InvoiceNumber, evt.StoreId, evt.GrandTotal,
            evt.Lines, evt.OccurredAt, evt.CustomerId, evt.TaxTotal, ct);

    /// <summary>Slice 10 Part B: walk-in sale attached after completion
    /// earns retroactively, exactly once under its own inbox key (the
    /// original walk-in completion already consumed its key).</summary>
    public Task<Result> HandleAsync(PosSaleCustomerAttached evt,
        CancellationToken ct = default) =>
        EarnForSaleAsync($"PosSaleCustomerAttached:{evt.SaleId}", evt.TenantId,
            evt.SaleId, evt.InvoiceNumber, evt.StoreId, evt.GrandTotal,
            evt.Lines, evt.OccurredAt, evt.CustomerId, evt.TaxTotal, ct);

    private async Task<Result> EarnForSaleAsync(string inboxKey, Guid tenantId,
        Guid saleId, string invoiceNumber, Guid storeId, decimal grandTotal,
        IReadOnlyList<PosSaleLineItem> lines, DateTimeOffset occurredAt,
        Guid? customerId, decimal? taxTotal, CancellationToken ct)
    {
        if (!await _inbox.TryRecordAsync(inboxKey, tenantId, ct))
        {
            return Result.Success();
        }

        if (customerId is null || customerId == Guid.Empty)
        {
            await _uow.SaveChangesAsync(ct);
            return Result.Success(); // walk-in sale: nothing to earn
        }

        var customer = await _posting.ResolveCustomerAsync(customerId.Value, ct);
        if (customer is null)
        {
            return Result.Failure(Errors.Validation(
                $"PosSaleCompleted {invoiceNumber} names unknown customer " +
                $"{customerId}; earn refused (fail-closed), will retry."));
        }

        if (customer.Status != Domain.Customer.Active)
        {
            await _uow.SaveChangesAsync(ct);
            return Result.Success(); // inactive/erased: no earn, ack
        }

        customer.RecordPurchase(occurredAt);

        if (!_options.EarnEnabled
            || _options.ExcludedStoreIds.Contains(storeId)
            || grandTotal < _options.MinimumBillAmount)
        {
            await _uow.SaveChangesAsync(ct);
            return Result.Success();
        }

        var accountResult = await _posting.EnsureAccountAsync(customer, ct);
        if (accountResult.IsFailure)
        {
            return Result.Failure(accountResult.Error!);
        }

        var account = accountResult.Value!;
        var earnBase = grandTotal;
        if (!_options.EarnOnTaxInclusiveTotal && taxTotal.HasValue)
        {
            earnBase -= taxTotal.Value;
        }

        if (_options.ExcludedSkuIds.Count > 0)
        {
            earnBase -= lines
                .Where(l => _options.ExcludedSkuIds.Contains(l.SkuId)
                            && l.LineAmount.HasValue)
                .Sum(l => l.LineAmount!.Value);
        }

        earnBase = Math.Max(earnBase, 0m);
        var multiplier = await _posting.TierMultiplierAsync(account, ct);
        var points = (int)Math.Floor(earnBase * _options.EarnPointsPerRupee * multiplier);
        if (_options.MaxPointsPerSale > 0)
        {
            points = Math.Min(points, _options.MaxPointsPerSale);
        }

        if (points > 0)
        {
            var earned = await _posting.EarnAsync(customer, account, points, saleId,
                $"pos-sale:{saleId}:earn",
                $"Earn on sale {invoiceNumber}", earnBase, ct);
            if (earned.IsFailure)
            {
                return Result.Failure(earned.Error!);
            }
        }

        await _uow.SaveChangesAsync(ct);
        return Result.Success();
    }
}

/// <summary>
/// Void reversal: claw back every earn recorded against the sale (shortfall
/// becomes audited points debt), restore points redeemed against it,
/// restore coupons redeemed on it, and reverse udhaar debits linked to it.
/// Each leg is idempotency-keyed, so a redelivery/replay is a no-op.
/// </summary>
public sealed class PosSaleVoidedHandler
{
    private readonly IInboxStore _inbox;
    private readonly ILoyaltyAccountRepository _accounts;
    private readonly ILoyaltyTransactionRepository _transactions;
    private readonly ICouponRepository _coupons;
    private readonly ICustomerCreditAccountRepository _creditAccounts;
    private readonly ICustomerCreditTransactionRepository _creditTxns;
    private readonly LoyaltyPostingService _posting;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;
    private readonly IUnitOfWork _uow;

    public PosSaleVoidedHandler(IInboxStore inbox, ILoyaltyAccountRepository accounts,
        ILoyaltyTransactionRepository transactions, ICouponRepository coupons,
        ICustomerCreditAccountRepository creditAccounts,
        ICustomerCreditTransactionRepository creditTxns, LoyaltyPostingService posting,
        IOutboxWriter outbox, ITenantProvider tenant, IUnitOfWork uow)
    {
        _inbox = inbox;
        _accounts = accounts;
        _transactions = transactions;
        _coupons = coupons;
        _creditAccounts = creditAccounts;
        _creditTxns = creditTxns;
        _posting = posting;
        _outbox = outbox;
        _tenant = tenant;
        _uow = uow;
    }

    public async Task<Result> HandleAsync(PosSaleVoided evt,
        CancellationToken ct = default)
    {
        if (!await _inbox.TryRecordAsync($"PosSaleVoided:{evt.SaleId}", evt.TenantId, ct))
        {
            return Result.Success();
        }

        var saleTxns = await RepoPaging.ListAllAsync(_transactions,
            t => t.SaleId == evt.SaleId, ct);

        foreach (var earn in saleTxns.Where(t => t.TxnType == LoyaltyTransaction.Earn))
        {
            var resolved = await ConsumerHelpers.ResolveAccountAsync(
                earn.LoyaltyAccountId, _accounts, _posting, ct);
            if (resolved is null)
            {
                continue;
            }

            var clawed = await _posting.ClawbackAsync(resolved.Value.Customer,
                resolved.Value.Account, earn.PointsDelta, evt.SaleId,
                $"pos-sale:{evt.SaleId}:void-clawback:{earn.Id}",
                $"Sale {evt.InvoiceNumber} voided.", "POS_SALE", evt.SaleId, ct);
            if (clawed.IsFailure)
            {
                return Result.Failure(clawed.Error!);
            }
        }

        foreach (var redeem in saleTxns.Where(t => t.TxnType == LoyaltyTransaction.Redeem))
        {
            var resolved = await ConsumerHelpers.ResolveAccountAsync(
                redeem.LoyaltyAccountId, _accounts, _posting, ct);
            if (resolved is null)
            {
                continue;
            }

            var restored = await _posting.RedeemReversalAsync(resolved.Value.Customer,
                resolved.Value.Account, -redeem.PointsDelta, evt.SaleId,
                $"pos-sale:{evt.SaleId}:redeem-reversal:{redeem.Id}",
                $"Redeem restored: sale {evt.InvoiceNumber} voided.", ct);
            if (restored.IsFailure)
            {
                return Result.Failure(restored.Error!);
            }
        }

        foreach (var coupon in await RepoPaging.ListAllAsync(_coupons,
                     c => c.RedeemedSaleId == evt.SaleId
                          && c.Status == Coupon.Redeemed, ct))
        {
            coupon.RestoreAfterVoid(DateTimeOffset.UtcNow);
        }

        foreach (var debit in await RepoPaging.ListAllAsync(_creditTxns,
                     t => t.SaleId == evt.SaleId && t.RemainingAmount > 0, ct))
        {
            var creditAccount = await _creditAccounts.GetByIdAsync(
                debit.CreditAccountId, ct);
            if (creditAccount is null)
            {
                continue;
            }

            var remaining = debit.RemainingAmount;
            var reversed = creditAccount.ReverseDebit(remaining, DateTimeOffset.UtcNow);
            debit.Allocate(remaining);
            if (reversed > 0)
            {
                var txn = CustomerCreditTransaction.Create(creditAccount.Id,
                    debit.CustomerId, evt.SaleId, CustomerCreditTransaction.Reversal,
                    reversed, creditAccount.BalanceDue, null,
                    $"pos-sale:{evt.SaleId}:credit-reversal:{debit.Id}",
                    $"Sale {evt.InvoiceNumber} voided.");
                if (txn.IsSuccess)
                {
                    _creditTxns.Add(txn.Value!);
                }

                await _outbox.AddAsync("CustomerCreditAccount", creditAccount.Id,
                    nameof(CustomerCreditRepaid),
                    new CustomerCreditRepaid(_tenant.TenantId, debit.CustomerId,
                        reversed, creditAccount.BalanceDue, DateTimeOffset.UtcNow), ct);
            }
        }

        await _uow.SaveChangesAsync(ct);
        return Result.Success();
    }
}

/// <summary>
/// Refund clawback on ReturnRefunded (the money-back event; ReturnReceived
/// alone may end in exchange where the customer keeps the value, so it
/// does not claw back). Proportional: floor(earned × refund ÷ earn base)
/// per refund — partial refunds sum to at most the earn. Manual earns
/// without an earn base are not auto-clawed (documented).
/// </summary>
public sealed class ReturnRefundedHandler
{
    private readonly IInboxStore _inbox;
    private readonly ILoyaltyAccountRepository _accounts;
    private readonly ILoyaltyTransactionRepository _transactions;
    private readonly LoyaltyPostingService _posting;
    private readonly IUnitOfWork _uow;
    private readonly ICustomerCreditAccountRepository? _creditAccounts;
    private readonly ICustomerCreditTransactionRepository? _creditTxns;
    private readonly IOutboxWriter? _outbox;
    private readonly ITenantProvider? _tenant;
    private readonly LoyaltyOptions _options;

    public ReturnRefundedHandler(IInboxStore inbox, ILoyaltyAccountRepository accounts,
        ILoyaltyTransactionRepository transactions, LoyaltyPostingService posting,
        IUnitOfWork uow, ICustomerCreditAccountRepository? creditAccounts = null,
        ICustomerCreditTransactionRepository? creditTxns = null,
        IOutboxWriter? outbox = null, ITenantProvider? tenant = null,
        LoyaltyOptions? options = null)
    {
        _inbox = inbox;
        _accounts = accounts;
        _transactions = transactions;
        _posting = posting;
        _uow = uow;
        _creditAccounts = creditAccounts;
        _creditTxns = creditTxns;
        _outbox = outbox;
        _tenant = tenant;
        _options = options ?? new LoyaltyOptions();
    }

    public async Task<Result> HandleAsync(ReturnRefunded evt,
        CancellationToken ct = default)
    {
        if (!await _inbox.TryRecordAsync($"ReturnRefunded:{evt.RefundId}",
                evt.TenantId, ct))
        {
            return Result.Success();
        }

        if (!string.Equals(evt.SourceType, "POS_SALE", StringComparison.OrdinalIgnoreCase))
        {
            await _uow.SaveChangesAsync(ct);
            return Result.Success();
        }

        // Slice 10 Part B refund-to-udhaar / refund-to-points: the money
        // leg lands in Customer (udhaar repaid FIFO / points credited at
        // the configured point value), idempotency-keyed by refund id.
        // Earn clawback below still applies (goods came back). Unknown
        // customer on these methods fails closed (nack/retry), never
        // silently dropped.
        var method = (evt.Method ?? string.Empty).Trim().ToUpperInvariant();
        if (method is "UDHAAR" or "POINTS")
        {
            if (evt.CustomerId is null || evt.CustomerId == Guid.Empty)
            {
                return Result.Failure(Errors.Validation(
                    $"{method} refund {evt.RefundId} names no customer; " +
                    "refused (fail-closed), will retry."));
            }

            var refundCustomer = await _posting.ResolveCustomerAsync(
                evt.CustomerId.Value, ct);
            if (refundCustomer is null)
            {
                return Result.Failure(Errors.Validation(
                    $"{method} refund {evt.RefundId} names unknown customer " +
                    $"{evt.CustomerId}; refused (fail-closed), will retry."));
            }

            if (method == "UDHAAR")
            {
                var repaid = await RepayUdhaarAsync(refundCustomer, evt, ct);
                if (repaid.IsFailure) return repaid;
            }
            else
            {
                var credited = await CreditPointsAsync(refundCustomer, evt, ct);
                if (credited.IsFailure) return credited;
            }
        }

        var earns = await RepoPaging.ListAllAsync(_transactions,
            t => t.SaleId == evt.SourceId && t.TxnType == LoyaltyTransaction.Earn, ct);
        foreach (var earn in earns)
        {
            if (earn.EarnBaseAmount is null or <= 0)
            {
                continue;
            }

            var points = (int)Math.Floor(
                earn.PointsDelta * evt.Amount / earn.EarnBaseAmount.Value);
            points = Math.Min(points, earn.PointsDelta);
            if (points <= 0)
            {
                continue;
            }

            var resolved = await ConsumerHelpers.ResolveAccountAsync(
                earn.LoyaltyAccountId, _accounts, _posting, ct);
            if (resolved is null)
            {
                continue;
            }

            var clawed = await _posting.ClawbackAsync(resolved.Value.Customer,
                resolved.Value.Account, points, evt.SourceId,
                $"return-refund:{evt.RefundId}:clawback:{earn.Id}",
                $"Refund {evt.Amount} on return {evt.ReturnId}: proportional clawback.",
                "RETURN", evt.ReturnId, ct);
            if (clawed.IsFailure)
            {
                return Result.Failure(clawed.Error!);
            }
        }

        await _uow.SaveChangesAsync(ct);
        return Result.Success();
    }

    private async Task<Result> RepayUdhaarAsync(Domain.Customer customer,
        ReturnRefunded evt, CancellationToken ct)
    {
        if (_creditAccounts is null || _creditTxns is null)
            return Result.Failure(Errors.Validation(
                "Udhaar refund cannot post: credit repositories not wired."));
        var key = $"return-refund:{evt.RefundId}:udhaar-repay";
        if (await _creditTxns.GetByIdempotencyKeyAsync(key, ct) is not null)
            return Result.Success();
        var account = await _creditAccounts.GetByCustomerIdAsync(customer.Id, ct);
        if (account is null || account.BalanceDue <= 0)
        {
            // Nothing owed: refunding to udhaar would invent credit.
            // Fail closed for a manager (refund method must change).
            return Result.Failure(Errors.Validation(
                $"UDHAAR refund {evt.RefundId}: customer has no udhaar " +
                "balance due; refused rather than inventing credit."));
        }

        var amount = Math.Min(evt.Amount, account.BalanceDue);
        var repaid = account.Repay(amount, DateTimeOffset.UtcNow);
        if (repaid.IsFailure) return repaid;
        // FIFO allocation against open debits.
        var remaining = amount;
        foreach (var debit in (await RepoPaging.ListAllAsync(_creditTxns,
                     t => t.CreditAccountId == account.Id
                          && t.RemainingAmount > 0, ct))
                 .OrderBy(t => t.CreatedAt))
        {
            if (remaining <= 0) break;
            var allocated = Math.Min(remaining, debit.RemainingAmount);
            debit.Allocate(allocated);
            remaining -= allocated;
        }

        var txn = CustomerCreditTransaction.Create(account.Id, customer.Id,
            evt.SourceId, CustomerCreditTransaction.Repayment, amount,
            account.BalanceDue, null, key,
            $"Refund to udhaar on return {evt.ReturnId}.");
        if (txn.IsSuccess) _creditTxns.Add(txn.Value!);
        if (_outbox is not null && _tenant is not null)
        {
            await _outbox.AddAsync("CustomerCreditAccount", account.Id,
                nameof(CustomerCreditRepaid),
                new CustomerCreditRepaid(_tenant.TenantId, customer.Id,
                    amount, account.BalanceDue, DateTimeOffset.UtcNow), ct);
        }

        return Result.Success();
    }

    private async Task<Result> CreditPointsAsync(Domain.Customer customer,
        ReturnRefunded evt, CancellationToken ct)
    {
        if (_options.PointValueRupees <= 0)
            return Result.Failure(Errors.Validation(
                "POINTS refund cannot post: point value is not configured."));
        var points = (int)Math.Floor(evt.Amount / _options.PointValueRupees);
        if (points <= 0)
            return Result.Failure(Errors.Validation(
                $"POINTS refund {evt.RefundId} of {evt.Amount} is below " +
                "one point's value; refused rather than rounding up."));
        var accountResult = await _posting.EnsureAccountAsync(customer, ct);
        if (accountResult.IsFailure) return Result.Failure(accountResult.Error!);
        var credited = await _posting.RedeemReversalAsync(customer,
            accountResult.Value!, points, evt.SourceId,
            $"return-refund:{evt.RefundId}:points-credit",
            $"Refund to points on return {evt.ReturnId}.", ct);
        return credited.IsFailure
            ? Result.Failure(credited.Error!) : Result.Success();
    }
}

/// <summary>Slice A: restore storefront loyalty points when an order
/// with a redemption is cancelled. Inbox-idempotent; no points / no
/// customer = no-op ack.</summary>
public sealed class OrderCancelledLoyaltyHandler(
    IInboxStore inbox, LoyaltyPostingService posting, IUnitOfWork uow)
{
    public async Task<Result> HandleAsync(OrderCancelled evt,
        CancellationToken ct = default)
    {
        if (evt.CustomerId is null || evt.LoyaltyPointsRedeemed <= 0)
            return Result.Success();
        if (!await inbox.TryRecordAsync(
                $"OrderCancelledLoyalty:{evt.OrderId}", evt.TenantId, ct))
            return Result.Success();
        var customer = await posting.ResolveCustomerAsync(evt.CustomerId.Value, ct);
        if (customer is null)
            return Result.Failure(Errors.Validation(
                $"Customer {evt.CustomerId} not found for loyalty restore."));
        var account = await posting.EnsureAccountAsync(customer, ct);
        if (account.IsFailure) return Result.Failure(account.Error!);
        var posted = await posting.RedeemReversalAsync(customer, account.Value!,
            evt.LoyaltyPointsRedeemed, evt.OrderId,
            $"order-cancelled:{evt.OrderId:N}",
            $"Order {evt.OrderNumber} cancelled; loyalty points restored.", ct);
        if (posted.IsFailure) return Result.Failure(posted.Error!);
        await uow.SaveChangesAsync(ct);
        return Result.Success();
    }
}
