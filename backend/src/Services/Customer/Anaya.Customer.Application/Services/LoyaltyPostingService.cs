using System.Linq.Expressions;
using Anaya.Customer.Application.Repositories;
using Anaya.Customer.Domain;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;

namespace Anaya.Customer.Application.Services;

/// <summary>Pages a repository fully (page size caps at 100 in the kernel).</summary>
internal static class RepoPaging
{
    public static async Task<List<T>> ListAllAsync<T>(IRepository<T> repo,
        Expression<Func<T, bool>>? predicate, CancellationToken ct) where T : class
    {
        var all = new List<T>();
        for (var page = 1; ; page++)
        {
            var batch = await repo.ListAsync(predicate, new PaginationParams(page, 100), ct);
            all.AddRange(batch.Items);
            if (batch.Items.Count < 100)
            {
                break;
            }
        }

        return all;
    }
}

public sealed record PostingOutcome(bool Replayed, int Balance, int Moved,
    int Shortfall = 0, int DebtOffset = 0);

/// <summary>
/// Slice 10 Part A: the one points-posting path, shared by the API commands
/// and the sale/void/refund consumers so earn/redeem/adjust/expire/clawback
/// can never diverge. Every posting is: idempotency check (S-E13.6 — replay
/// is a no-op), balance mutation (never below zero; clawback shortfall
/// becomes points debt, audited), append-only transaction row, points-lot
/// credit (expiry-bearing) or FIFO lot consumption, tier recompute, outbox
/// event — all in the caller's unit of work (the caller saves).
/// </summary>
public sealed class LoyaltyPostingService
{
    private readonly ICustomerRepository _customers;
    private readonly ILoyaltyAccountRepository _accounts;
    private readonly ILoyaltyTransactionRepository _transactions;
    private readonly ILoyaltyPointsLotRepository _lots;
    private readonly ILoyaltyTierRepository _tiers;
    private readonly ICustomerAuditLogRepository _audit;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;
    private readonly LoyaltyOptions _options;

    public LoyaltyPostingService(ICustomerRepository customers,
        ILoyaltyAccountRepository accounts,
        ILoyaltyTransactionRepository transactions,
        ILoyaltyPointsLotRepository lots, ILoyaltyTierRepository tiers,
        ICustomerAuditLogRepository audit, IOutboxWriter outbox,
        ITenantProvider tenant, LoyaltyOptions options)
    {
        _customers = customers;
        _accounts = accounts;
        _transactions = transactions;
        _lots = lots;
        _tiers = tiers;
        _audit = audit;
        _outbox = outbox;
        _tenant = tenant;
        _options = options;
    }

    /// <summary>Follows the merged_into pointer to the live survivor.</summary>
    public async Task<Domain.Customer?> ResolveCustomerAsync(Guid customerId,
        CancellationToken ct)
    {
        var customer = await _customers.GetByIdAsync(customerId, ct);
        var hops = 0;
        while (customer is { Status: Domain.Customer.Merged, MergedIntoCustomerId: not null }
               && hops++ < 10)
        {
            customer = await _customers.GetByIdAsync(customer.MergedIntoCustomerId.Value, ct);
        }

        return customer;
    }

    /// <summary>Gets the customer's account, auto-enrolling an ACTIVE
    /// customer who has none (earn on a quick-created customer must not
    /// silently lose points — adopted, reversible).</summary>
    public async Task<Result<LoyaltyAccount>> EnsureAccountAsync(
        Domain.Customer customer, CancellationToken ct)
    {
        var existing = await _accounts.GetByCustomerIdAsync(customer.Id, ct);
        if (existing is not null)
        {
            return Result<LoyaltyAccount>.Success(existing);
        }

        if (customer.Status != Domain.Customer.Active)
        {
            return Result<LoyaltyAccount>.Failure(Errors.Validation(
                $"Customer is {customer.Status}; no loyalty account can be opened."));
        }

        var created = LoyaltyAccount.Create(customer.Id);
        if (created.IsFailure)
        {
            return Result<LoyaltyAccount>.Failure(created.Error!);
        }

        var account = created.Value!;
        _accounts.Add(account);
        await _outbox.AddAsync("LoyaltyAccount", account.Id,
            nameof(LoyaltyAccountCreated),
            new LoyaltyAccountCreated(_tenant.TenantId, customer.Id, account.Id,
                DateTimeOffset.UtcNow), ct);
        return Result<LoyaltyAccount>.Success(account);
    }

    public async Task<Result<PostingOutcome>> EarnAsync(Domain.Customer customer,
        LoyaltyAccount account, int points, Guid? saleId, string? idempotencyKey,
        string? reason, decimal? earnBaseAmount, CancellationToken ct)
    {
        var replay = await CheckReplayAsync(account, idempotencyKey, ct);
        if (replay is not null)
        {
            return replay;
        }

        var oldTier = account.Tier;
        var earned = account.EarnPoints(points);
        if (earned.IsFailure)
        {
            return Result<PostingOutcome>.Failure(earned.Error!);
        }

        var (credited, debtOffset) = earned.Value;
        var txn = await AddTxnAsync(account, saleId, points, LoyaltyTransaction.Earn,
            idempotencyKey, reason, null, null, earnBaseAmount, ct);
        if (txn.IsFailure)
        {
            return Result<PostingOutcome>.Failure(txn.Error!);
        }

        if (credited > 0)
        {
            AddLot(account, txn.Value!.Id, credited);
        }

        await MaybeTierChangedAsync(customer, account, oldTier, ct);
        await _outbox.AddAsync("LoyaltyAccount", account.Id, nameof(LoyaltyPointsEarned),
            new LoyaltyPointsEarned(_tenant.TenantId, customer.Id, account.Id, saleId,
                points, account.PointsBalance, DateTimeOffset.UtcNow), ct);
        return Result<PostingOutcome>.Success(new PostingOutcome(false,
            account.PointsBalance, credited, 0, debtOffset));
    }

    public async Task<Result<PostingOutcome>> RedeemAsync(Domain.Customer customer,
        LoyaltyAccount account, int points, Guid? saleId, string? idempotencyKey,
        string? reason, CancellationToken ct)
    {
        var replay = await CheckReplayAsync(account, idempotencyKey, ct);
        if (replay is not null)
        {
            return replay;
        }

        var oldTier = account.Tier;
        var redeemed = account.RedeemPoints(points);
        if (redeemed.IsFailure)
        {
            return Result<PostingOutcome>.Failure(redeemed.Error!);
        }

        var txn = await AddTxnAsync(account, saleId, -points, LoyaltyTransaction.Redeem,
            idempotencyKey, reason, null, null, null, ct);
        if (txn.IsFailure)
        {
            return Result<PostingOutcome>.Failure(txn.Error!);
        }

        await ConsumeLotsAsync(account, points, ct);
        await MaybeTierChangedAsync(customer, account, oldTier, ct);
        await _outbox.AddAsync("LoyaltyAccount", account.Id, nameof(LoyaltyPointsRedeemed),
            new LoyaltyPointsRedeemed(_tenant.TenantId, customer.Id, account.Id, saleId,
                points, account.PointsBalance, DateTimeOffset.UtcNow), ct);
        return Result<PostingOutcome>.Success(new PostingOutcome(false,
            account.PointsBalance, points));
    }

    public async Task<Result<PostingOutcome>> AdjustAsync(Domain.Customer customer,
        LoyaltyAccount account, int pointsDelta, Guid? saleId, string? idempotencyKey,
        string? reason, CancellationToken ct)
    {
        var replay = await CheckReplayAsync(account, idempotencyKey, ct);
        if (replay is not null)
        {
            return replay;
        }

        var oldTier = account.Tier;
        var adjusted = account.AdjustPoints(pointsDelta);
        if (adjusted.IsFailure)
        {
            return Result<PostingOutcome>.Failure(adjusted.Error!);
        }

        var txn = await AddTxnAsync(account, saleId, pointsDelta, LoyaltyTransaction.Adjust,
            idempotencyKey, reason, null, null, null, ct);
        if (txn.IsFailure)
        {
            return Result<PostingOutcome>.Failure(txn.Error!);
        }

        if (pointsDelta > 0)
        {
            AddLot(account, txn.Value!.Id, pointsDelta);
        }
        else
        {
            await ConsumeLotsAsync(account, -pointsDelta, ct);
        }

        await MaybeTierChangedAsync(customer, account, oldTier, ct);
        await _outbox.AddAsync("LoyaltyAccount", account.Id, nameof(LoyaltyPointsAdjusted),
            new LoyaltyPointsAdjusted(_tenant.TenantId, customer.Id, account.Id, saleId,
                pointsDelta, account.PointsBalance, DateTimeOffset.UtcNow), ct);
        return Result<PostingOutcome>.Success(new PostingOutcome(false,
            account.PointsBalance, pointsDelta));
    }

    /// <summary>Manual expiry of N points (oldest lots first). The scheduled
    /// sweep is <see cref="ExpireDueAsync"/>.</summary>
    public async Task<Result<PostingOutcome>> ExpireAsync(Domain.Customer customer,
        LoyaltyAccount account, int points, Guid? saleId, string? idempotencyKey,
        string? reason, CancellationToken ct)
    {
        var replay = await CheckReplayAsync(account, idempotencyKey, ct);
        if (replay is not null)
        {
            return replay;
        }

        if (points <= 0 || points > account.PointsBalance)
        {
            return Result<PostingOutcome>.Failure(Errors.Validation(
                $"Cannot expire {points} points: balance is {account.PointsBalance}."));
        }

        var oldTier = account.Tier;
        account.AdjustPoints(-points);
        var txn = await AddTxnAsync(account, saleId, -points, LoyaltyTransaction.Expire,
            idempotencyKey, reason ?? "Manual expiry", null, null, null, ct);
        if (txn.IsFailure)
        {
            return Result<PostingOutcome>.Failure(txn.Error!);
        }

        await ConsumeLotsAsync(account, points, ct);
        await MaybeTierChangedAsync(customer, account, oldTier, ct);
        await _outbox.AddAsync("LoyaltyAccount", account.Id, nameof(LoyaltyPointsExpired),
            new LoyaltyPointsExpired(_tenant.TenantId, customer.Id, account.Id, points,
                account.PointsBalance, DateTimeOffset.UtcNow), ct);
        return Result<PostingOutcome>.Success(new PostingOutcome(false,
            account.PointsBalance, points));
    }

    /// <summary>Void/refund clawback: deduct what exists, shortfall becomes
    /// audited points debt. Balance never below zero, never silent.</summary>
    public async Task<Result<PostingOutcome>> ClawbackAsync(Domain.Customer customer,
        LoyaltyAccount account, int points, Guid? saleId, string? idempotencyKey,
        string reason, string? referenceType, Guid? referenceId, CancellationToken ct)
    {
        var replay = await CheckReplayAsync(account, idempotencyKey, ct);
        if (replay is not null)
        {
            return replay;
        }

        var oldTier = account.Tier;
        var clawed = account.ClawbackPoints(points);
        if (clawed.IsFailure)
        {
            return Result<PostingOutcome>.Failure(clawed.Error!);
        }

        var (deducted, shortfall) = clawed.Value;
        var txn = await AddTxnAsync(account, saleId, -deducted, LoyaltyTransaction.Clawback,
            idempotencyKey,
            shortfall > 0 ? $"{reason} Shortfall {shortfall} recorded as points debt." : reason,
            referenceType, referenceId, null, ct);
        if (txn.IsFailure)
        {
            return Result<PostingOutcome>.Failure(txn.Error!);
        }

        if (deducted > 0)
        {
            await ConsumeLotsAsync(account, deducted, ct);
        }

        if (shortfall > 0)
        {
            var audit = CustomerAuditLog.Create(customer.Id,
                CustomerAuditLog.ClawbackShortfall, null, null, reason,
                $"sale={saleId} clawback={points} deducted={deducted} shortfallDebt={shortfall}");
            if (audit.IsSuccess)
            {
                _audit.Add(audit.Value!);
            }
        }

        await MaybeTierChangedAsync(customer, account, oldTier, ct);
        await _outbox.AddAsync("LoyaltyAccount", account.Id,
            nameof(LoyaltyPointsClawedBack),
            new LoyaltyPointsClawedBack(_tenant.TenantId, customer.Id, account.Id, saleId,
                deducted, shortfall, account.PointsBalance, DateTimeOffset.UtcNow), ct);
        return Result<PostingOutcome>.Success(new PostingOutcome(false,
            account.PointsBalance, deducted, shortfall));
    }

    /// <summary>Void restores points redeemed against the sale.</summary>
    public async Task<Result<PostingOutcome>> RedeemReversalAsync(
        Domain.Customer customer, LoyaltyAccount account, int points, Guid? saleId,
        string? idempotencyKey, string reason, CancellationToken ct)
    {
        var replay = await CheckReplayAsync(account, idempotencyKey, ct);
        if (replay is not null)
        {
            return replay;
        }

        var oldTier = account.Tier;
        account.CreditPoints(points);
        var txn = await AddTxnAsync(account, saleId, points,
            LoyaltyTransaction.RedeemReversal, idempotencyKey, reason, null, null, null, ct);
        if (txn.IsFailure)
        {
            return Result<PostingOutcome>.Failure(txn.Error!);
        }

        if (points > 0)
        {
            AddLot(account, txn.Value!.Id, points);
        }

        await MaybeTierChangedAsync(customer, account, oldTier, ct);
        await _outbox.AddAsync("LoyaltyAccount", account.Id, nameof(LoyaltyPointsAdjusted),
            new LoyaltyPointsAdjusted(_tenant.TenantId, customer.Id, account.Id, saleId,
                points, account.PointsBalance, DateTimeOffset.UtcNow), ct);
        return Result<PostingOutcome>.Success(new PostingOutcome(false,
            account.PointsBalance, points));
    }

    /// <summary>
    /// Scheduled expiry sweep (worker + manual command): expires every open
    /// lot past its expiry, per account, then reports liability. Tenant
    /// scope is the caller's (worker overrides per tenant).
    /// </summary>
    public async Task<ExpireDuePointsResponse> ExpireDueAsync(DateTimeOffset now,
        CancellationToken ct)
    {
        var expiredLots = await _lots.ListExpiredOpenAsync(now, 1000, ct);
        var touched = 0;
        var totalExpired = 0;
        foreach (var group in expiredLots.GroupBy(l => l.LoyaltyAccountId))
        {
            var account = await _accounts.GetByIdAsync(group.Key, ct);
            if (account is null)
            {
                continue;
            }

            var customer = await _customers.GetByIdAsync(account.CustomerId, ct);
            if (customer is null)
            {
                continue;
            }

            // Never expire more than the balance holds (legacy lot/balance
            // drift expires only what exists; lots are zeroed either way).
            var lotPoints = group.Sum(l => l.RemainingPoints);
            var toExpire = Math.Min(lotPoints, account.PointsBalance);
            foreach (var lot in group)
            {
                lot.Consume(lot.RemainingPoints);
            }

            if (toExpire <= 0)
            {
                continue;
            }

            var oldTier = account.Tier;
            account.AdjustPoints(-toExpire);
            await AddTxnAsync(account, null, -toExpire, LoyaltyTransaction.Expire,
                $"expire-lot:{group.First().Id}", "Scheduled points expiry",
                null, null, null, ct);
            await MaybeTierChangedAsync(customer, account, oldTier, ct);
            await _outbox.AddAsync("LoyaltyAccount", account.Id,
                nameof(LoyaltyPointsExpired),
                new LoyaltyPointsExpired(_tenant.TenantId, customer.Id, account.Id,
                    toExpire, account.PointsBalance, now), ct);
            touched++;
            totalExpired += toExpire;
        }

        var liability = await LiabilityAsync(ct);
        return new ExpireDuePointsResponse(touched, totalExpired, liability);
    }

    public async Task<LoyaltyLiabilityResponse> LiabilityAsync(CancellationToken ct)
    {
        var accounts = await RepoPaging.ListAllAsync(_accounts, null, ct);
        long outstanding = accounts.Sum(a => (long)a.PointsBalance);
        long debt = accounts.Sum(a => (long)a.PointsDebt);
        return new LoyaltyLiabilityResponse(outstanding, debt,
            _options.PointValueRupees,
            Math.Round(outstanding * _options.PointValueRupees, 2),
            accounts.Count, DateTimeOffset.UtcNow);
    }

    /// <summary>Emits the liability feed event for Finance (Slice 12).</summary>
    public async Task<LoyaltyLiabilityResponse> ReportLiabilityAsync(CancellationToken ct)
    {
        var liability = await LiabilityAsync(ct);
        await _outbox.AddAsync("LoyaltyLiability", _tenant.TenantId,
            nameof(LoyaltyLiabilityReported),
            new LoyaltyLiabilityReported(_tenant.TenantId, liability.OutstandingPoints,
                liability.PointValueRupees, liability.LiabilityRupees, liability.AsOf), ct);
        return liability;
    }

    public async Task<string?> RecalculateTierAsync(int pointsBalance, CancellationToken ct)
    {
        var all = await RepoPaging.ListAllAsync(_tiers, null, ct);
        return all.Where(t => t.MinPoints <= pointsBalance)
            .OrderByDescending(t => t.MinPoints)
            .ThenBy(t => t.CreatedAt)
            .ThenBy(t => t.Id)
            .FirstOrDefault()?.Name;
    }

    public async Task<decimal> TierMultiplierAsync(LoyaltyAccount account,
        CancellationToken ct)
    {
        if (account.Tier is null)
        {
            return 1m;
        }

        var all = await RepoPaging.ListAllAsync(_tiers, null, ct);
        return all.FirstOrDefault(t => string.Equals(t.Name, account.Tier,
            StringComparison.OrdinalIgnoreCase))?.Multiplier ?? 1m;
    }

    private async Task<Result<PostingOutcome>?> CheckReplayAsync(LoyaltyAccount account,
        string? idempotencyKey, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(idempotencyKey))
        {
            return null;
        }

        var existing = await _transactions.GetByIdempotencyKeyAsync(
            idempotencyKey.Trim(), ct);
        if (existing is null)
        {
            return null;
        }

        if (existing.LoyaltyAccountId != account.Id)
        {
            return Result<PostingOutcome>.Failure(Errors.Conflict(
                "IdempotencyKey was already used for a different loyalty account."));
        }

        // Replay: no-op, return the account as it stands.
        return Result<PostingOutcome>.Success(new PostingOutcome(true,
            account.PointsBalance, 0));
    }

    private Task<Result<LoyaltyTransaction>> AddTxnAsync(LoyaltyAccount account,
        Guid? saleId, int pointsDelta, string txnType, string? idempotencyKey,
        string? reason, string? referenceType, Guid? referenceId,
        decimal? earnBaseAmount, CancellationToken ct)
    {
        var txn = LoyaltyTransaction.Create(account.Id, saleId, pointsDelta, txnType,
            account.PointsBalance, idempotencyKey, reason, referenceType, referenceId,
            earnBaseAmount);
        if (txn.IsSuccess)
        {
            _transactions.Add(txn.Value!);
        }

        return Task.FromResult(txn);
    }

    private void AddLot(LoyaltyAccount account, Guid sourceTxnId, int points)
    {
        var lot = LoyaltyPointsLot.Create(account.Id, sourceTxnId, points,
            DateTimeOffset.UtcNow.AddMonths(Math.Max(_options.PointsExpiryMonths, 1)));
        if (lot.IsSuccess)
        {
            _lots.Add(lot.Value!);
        }
    }

    private async Task ConsumeLotsAsync(LoyaltyAccount account, int points,
        CancellationToken ct)
    {
        var remaining = points;
        foreach (var lot in await _lots.ListOpenByAccountAsync(account.Id, ct))
        {
            if (remaining <= 0)
            {
                break;
            }

            remaining -= lot.Consume(remaining);
        }
        // Legacy balances without lots under-consume here; the balance is
        // the truth and the opening-lot backfill (DDL) closes the gap.
    }

    private async Task MaybeTierChangedAsync(Domain.Customer customer,
        LoyaltyAccount account, string? oldTier, CancellationToken ct)
    {
        var newTier = await RecalculateTierAsync(account.PointsBalance, ct);
        if (newTier == oldTier)
        {
            return;
        }

        account.SetTier(newTier);
        await _outbox.AddAsync("LoyaltyAccount", account.Id, nameof(LoyaltyTierChanged),
            new LoyaltyTierChanged(_tenant.TenantId, customer.Id, account.Id,
                oldTier, newTier, account.PointsBalance, DateTimeOffset.UtcNow), ct);
    }
}
