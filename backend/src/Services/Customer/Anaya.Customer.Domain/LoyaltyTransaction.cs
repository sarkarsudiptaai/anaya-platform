using Anaya.Shared.Kernel;

namespace Anaya.Customer.Domain;

/// <summary>
/// One row of the append-only loyalty points history. Points are earned,
/// redeemed or adjusted; history is never edited, only added to. The delta is
/// signed and its sign follows the direction: EARN is positive, REDEEM is
/// negative, ADJUST is either (but never zero). Expiry is recorded as an
/// ADJUST with a negative delta — the DDL carries no EXPIRE type, so no new
/// type is invented here. This entity deliberately does NOT implement
/// <c>IAuditable</c>: the table has no updated_at / version columns.
/// </summary>
public sealed class LoyaltyTransaction : IHasTenant, IHasCreatedAt
{
    public const string Earn = "EARN";
    public const string Redeem = "REDEEM";
    public const string Adjust = "ADJUST";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid LoyaltyAccountId { get; private set; }
    /// <summary>References pos.sales; no FK across services.</summary>
    public Guid? SaleId { get; private set; }
    public int PointsDelta { get; private set; }
    public string TxnType { get; private set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; set; }

    // EF Core.
    private LoyaltyTransaction()
    {
    }

    private LoyaltyTransaction(Guid loyaltyAccountId, Guid? saleId, int pointsDelta,
        string txnType)
    {
        Id = Guid.NewGuid();
        LoyaltyAccountId = loyaltyAccountId;
        SaleId = saleId;
        PointsDelta = pointsDelta;
        TxnType = txnType;
    }

    public static Result<LoyaltyTransaction> Create(Guid loyaltyAccountId, Guid? saleId,
        int pointsDelta, string txnType)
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

        if (txnType is not (Earn or Redeem or Adjust))
        {
            return Result<LoyaltyTransaction>.Failure(Errors.Validation(
                "TxnType must be EARN, REDEEM or ADJUST."));
        }

        if (txnType == Earn && pointsDelta <= 0)
        {
            return Result<LoyaltyTransaction>.Failure(Errors.Validation(
                "An EARN transaction must have a positive PointsDelta."));
        }

        if (txnType == Redeem && pointsDelta >= 0)
        {
            return Result<LoyaltyTransaction>.Failure(Errors.Validation(
                "A REDEEM transaction must have a negative PointsDelta."));
        }

        if (txnType == Adjust && pointsDelta == 0)
        {
            return Result<LoyaltyTransaction>.Failure(Errors.Validation(
                "An ADJUST transaction must have a non-zero PointsDelta."));
        }

        return Result<LoyaltyTransaction>.Success(new LoyaltyTransaction(loyaltyAccountId,
            saleId, pointsDelta, txnType));
    }
}
