using Anaya.Shared.Kernel;

namespace Anaya.Customer.Domain;

/// <summary>
/// One row of the append-only loyalty points history. History is never
/// edited, only added to. Slice 10 Part A widens the types beyond
/// EARN/REDEEM/ADJUST: EXPIRE (lot expiry), CLAWBACK (void/refund reversal;
/// delta is what was actually deducted, so it may be zero when the whole
/// clawback became points debt — the shortfall is in the reason/audit and
/// on the account), REDEEM_REVERSAL (void restores redeemed points),
/// MERGE_IN / MERGE_OUT. Every mutation may carry an idempotency key
/// (unique per tenant when present — replay is a no-op returning the
/// original), a reason, a reference (return/coupon/merge id) and the
/// balance after. EARN rows carry the earn base amount so a later refund
/// clawback is proportional to what was actually earned on, never guessed.
/// </summary>
public sealed class LoyaltyTransaction : IHasTenant, IHasCreatedAt
{
    public const string Earn = "EARN";
    public const string Redeem = "REDEEM";
    public const string Adjust = "ADJUST";
    public const string Expire = "EXPIRE";
    public const string Clawback = "CLAWBACK";
    public const string RedeemReversal = "REDEEM_REVERSAL";
    public const string MergeIn = "MERGE_IN";
    public const string MergeOut = "MERGE_OUT";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid LoyaltyAccountId { get; private set; }
    /// <summary>References pos.sales; no FK across services.</summary>
    public Guid? SaleId { get; private set; }
    public int PointsDelta { get; private set; }
    public string TxnType { get; private set; } = string.Empty;
    public int? BalanceAfter { get; private set; }
    public string? IdempotencyKey { get; private set; }
    public string? Reason { get; private set; }
    public string? ReferenceType { get; private set; }
    public Guid? ReferenceId { get; private set; }
    public decimal? EarnBaseAmount { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }

    // EF Core.
    private LoyaltyTransaction()
    {
    }

    private LoyaltyTransaction(Guid loyaltyAccountId, Guid? saleId, int pointsDelta,
        string txnType, int? balanceAfter, string? idempotencyKey, string? reason,
        string? referenceType, Guid? referenceId, decimal? earnBaseAmount)
    {
        Id = Guid.NewGuid();
        LoyaltyAccountId = loyaltyAccountId;
        SaleId = saleId;
        PointsDelta = pointsDelta;
        TxnType = txnType;
        BalanceAfter = balanceAfter;
        IdempotencyKey = idempotencyKey;
        Reason = reason;
        ReferenceType = referenceType;
        ReferenceId = referenceId;
        EarnBaseAmount = earnBaseAmount;
    }

    public static Result<LoyaltyTransaction> Create(Guid loyaltyAccountId, Guid? saleId,
        int pointsDelta, string txnType,
        int? balanceAfter = null, string? idempotencyKey = null, string? reason = null,
        string? referenceType = null, Guid? referenceId = null,
        decimal? earnBaseAmount = null)
    {
        if (loyaltyAccountId == Guid.Empty)
        {
            return Result<LoyaltyTransaction>.Failure(Errors.Validation(
                "LoyaltyAccountId is required."));
        }

        if (saleId.HasValue && saleId.Value == Guid.Empty)
        {
            return Result<LoyaltyTransaction>.Failure(Errors.Validation(
                "SaleId must not be empty when given."));
        }

        var signOk = txnType switch
        {
            Earn => pointsDelta > 0,
            Redeem or Expire or MergeOut => pointsDelta < 0,
            // Zero only when the whole clawback became debt, or a merge of
            // a zero balance; the row still records the fact.
            Clawback => pointsDelta <= 0,
            RedeemReversal or MergeIn => pointsDelta >= 0,
            Adjust => pointsDelta != 0,
            _ => false,
        };
        if (!signOk)
        {
            return Result<LoyaltyTransaction>.Failure(Errors.Validation(
                $"TxnType '{txnType}' with PointsDelta {pointsDelta} is not valid."));
        }

        if (idempotencyKey is not null && string.IsNullOrWhiteSpace(idempotencyKey))
        {
            return Result<LoyaltyTransaction>.Failure(Errors.Validation(
                "IdempotencyKey must not be blank when given."));
        }

        return Result<LoyaltyTransaction>.Success(new LoyaltyTransaction(
            loyaltyAccountId, saleId, pointsDelta, txnType, balanceAfter,
            idempotencyKey?.Trim(), reason?.Trim(), referenceType?.Trim(),
            referenceId, earnBaseAmount));
    }
}

/// <summary>
/// One points lot: the expiry-bearing remainder of a credit (earn, positive
/// adjust, redeem reversal, merge-in). Debits consume lots oldest-expiry
/// first (FIFO); the expiry sweep expires lots past <see cref="ExpiresAt"/>.
/// Invariant: account balance = sum of lot remainders for accounts whose
/// credits all created lots (pre-Slice-10 balances get an opening lot in
/// the DDL block). RemainingPoints is a projection — the transaction
/// history above stays append-only.
/// </summary>
public sealed class LoyaltyPointsLot : IAuditable
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid LoyaltyAccountId { get; private set; }
    public Guid? SourceTransactionId { get; private set; }
    public int OriginalPoints { get; private set; }
    public int RemainingPoints { get; private set; }
    public DateTimeOffset ExpiresAt { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    private LoyaltyPointsLot()
    {
    }

    private LoyaltyPointsLot(Guid loyaltyAccountId, Guid? sourceTransactionId,
        int points, DateTimeOffset expiresAt)
    {
        Id = Guid.NewGuid();
        LoyaltyAccountId = loyaltyAccountId;
        SourceTransactionId = sourceTransactionId;
        OriginalPoints = points;
        RemainingPoints = points;
        ExpiresAt = expiresAt;
    }

    public static Result<LoyaltyPointsLot> Create(Guid loyaltyAccountId,
        Guid? sourceTransactionId, int points, DateTimeOffset expiresAt)
    {
        if (loyaltyAccountId == Guid.Empty)
        {
            return Result<LoyaltyPointsLot>.Failure(Errors.Validation(
                "LoyaltyAccountId is required."));
        }

        if (points <= 0)
        {
            return Result<LoyaltyPointsLot>.Failure(Errors.Validation(
                "Lot points must be positive."));
        }

        return Result<LoyaltyPointsLot>.Success(new LoyaltyPointsLot(
            loyaltyAccountId, sourceTransactionId, points, expiresAt));
    }

    /// <summary>Merge: the lot (and its expiry) follows the survivor.</summary>
    public void ReassignTo(Guid loyaltyAccountId) => LoyaltyAccountId = loyaltyAccountId;

    /// <summary>Consumes up to <paramref name="points"/> from this lot;
    /// returns how many were taken.</summary>
    public int Consume(int points)
    {
        var taken = Math.Min(RemainingPoints, Math.Max(points, 0));
        RemainingPoints -= taken;
        return taken;
    }
}

/// <summary>
/// Append-only audit for sensitive customer actions (merge, erase, consent,
/// credit-limit change, clawback shortfall). Actor is from the JWT;
/// approver (maker-checker second person) is recorded where the command
/// requires one and must differ from the actor.
/// </summary>
public sealed class CustomerAuditLog : IHasTenant, IHasCreatedAt
{
    public const string Merge = "MERGE";
    public const string Erase = "ERASE";
    public const string Consent = "CONSENT";
    public const string CreditLimit = "CREDIT_LIMIT";
    public const string ClawbackShortfall = "CLAWBACK_SHORTFALL";
    public const string Export = "EXPORT";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid CustomerId { get; private set; }
    public string Action { get; private set; } = string.Empty;
    public Guid? ActorId { get; private set; }
    public Guid? ApproverId { get; private set; }
    public string? Reason { get; private set; }
    public string? Detail { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }

    private CustomerAuditLog()
    {
    }

    public static Result<CustomerAuditLog> Create(Guid customerId, string action,
        Guid? actorId, Guid? approverId, string? reason, string? detail)
    {
        if (customerId == Guid.Empty || string.IsNullOrWhiteSpace(action))
        {
            return Result<CustomerAuditLog>.Failure(Errors.Validation(
                "CustomerId and Action are required for an audit row."));
        }

        return Result<CustomerAuditLog>.Success(new CustomerAuditLog
        {
            Id = Guid.NewGuid(),
            CustomerId = customerId,
            Action = action.Trim(),
            ActorId = actorId,
            ApproverId = approverId,
            Reason = reason?.Trim(),
            Detail = detail?.Trim(),
        });
    }
}
