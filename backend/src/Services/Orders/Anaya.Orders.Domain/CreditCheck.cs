using Anaya.Shared.Kernel;

namespace Anaya.Orders.Domain;

/// <summary>
/// The B2B credit gate (ATP-13) for one order, recorded before any stock is
/// reserved for it. A BLOCKED result holds the order — it cannot be confirmed
/// until a later check approves it. The result is decided by the handler
/// (customer ACTIVE and the requested amount inside the unused limit);
/// this record only carries the decision and when it was made.
/// </summary>
public sealed class CreditCheck : IAuditable
{
    public const string Approved = "APPROVED";
    public const string Blocked = "BLOCKED";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    /// <summary>References b2b_customers; in-service FK.</summary>
    public Guid B2bCustomerId { get; private set; }
    /// <summary>References orders; in-service FK.</summary>
    public Guid OrderId { get; private set; }
    public decimal RequestedAmount { get; private set; }
    public string Result { get; private set; } = Blocked;
    public DateTimeOffset CheckedAt { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // EF Core.
    private CreditCheck()
    {
    }

    private CreditCheck(Guid b2bCustomerId, Guid orderId, decimal requestedAmount,
        string result)
    {
        Id = Guid.NewGuid();
        B2bCustomerId = b2bCustomerId;
        OrderId = orderId;
        RequestedAmount = requestedAmount;
        Result = result;
        CheckedAt = DateTimeOffset.UtcNow;
    }

    public static Result<CreditCheck> Create(Guid b2bCustomerId, Guid orderId,
        decimal requestedAmount, string result)
    {
        if (b2bCustomerId == Guid.Empty)
        {
            return Result<CreditCheck>.Failure(Errors.Validation("B2bCustomerId is required."));
        }

        if (orderId == Guid.Empty)
        {
            return Result<CreditCheck>.Failure(Errors.Validation("OrderId is required."));
        }

        if (requestedAmount < 0)
        {
            return Result<CreditCheck>.Failure(Errors.Validation(
                "RequestedAmount cannot be negative."));
        }

        if (result is not (Approved or Blocked))
        {
            return Result<CreditCheck>.Failure(Errors.Validation(
                "Result must be APPROVED or BLOCKED."));
        }

        return Result<CreditCheck>.Success(new CreditCheck(b2bCustomerId, orderId,
            requestedAmount, result));
    }
}
