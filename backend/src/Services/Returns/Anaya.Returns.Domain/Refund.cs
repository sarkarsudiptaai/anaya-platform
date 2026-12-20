using Anaya.Shared.Kernel;

namespace Anaya.Returns.Domain;

/// <summary>
/// Money back to the customer. Approval is separate from processing, so a
/// refund can be held for review (anomaly A03 refund fraud): PENDING →
/// APPROVED → PROCESSED, FAILED from PENDING or APPROVED. Processing a refund
/// is what marks the return REFUNDED. The amount is capped in the handler
/// against the ReturnedValue snapshot stored on the return lines at receipt
/// (adopted decision D-A9, 2026-12-19 — the caller-declared value is
/// retired), cumulatively across non-FAILED refunds, and the approval step
/// is this service's fraud control. Refunds are audit records — never
/// updated or deleted.
/// </summary>
public sealed class Refund : IAuditable
{
    public const string Pending = "PENDING";
    public const string Approved = "APPROVED";
    public const string Processed = "PROCESSED";
    public const string Failed = "FAILED";

    public const string Cash = "CASH";
    public const string Upi = "UPI";
    public const string Card = "CARD";
    public const string Bank = "BANK";
    // Slice 10 Part B: refund lands in Customer — udhaar repaid or
    // points credited — only against an identified customer.
    public const string Udhaar = "UDHAAR";
    public const string Points = "POINTS";

    public static bool RequiresCustomer(string method) =>
        method is Udhaar or Points;

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    /// <summary>References returns; in-service FK.</summary>
    public Guid ReturnId { get; private set; }
    public decimal Amount { get; private set; }
    public string Method { get; private set; } = Cash;
    public string Status { get; private set; } = Pending;
    public DateTimeOffset? ProcessedAt { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // EF Core.
    private Refund()
    {
    }

    private Refund(Guid returnId, decimal amount, string method)
    {
        Id = Guid.NewGuid();
        ReturnId = returnId;
        Amount = amount;
        Method = method;
    }

    public static Result<Refund> Create(Guid returnId, decimal amount, string method)
    {
        if (returnId == Guid.Empty)
        {
            return Result<Refund>.Failure(Errors.Validation("ReturnId is required."));
        }

        if (amount <= 0)
        {
            return Result<Refund>.Failure(Errors.Validation(
                "Amount must be greater than zero."));
        }

        if (method is not (Cash or Upi or Card or Bank or Udhaar or Points))
        {
            return Result<Refund>.Failure(Errors.Validation(
                "Method must be CASH, UPI, CARD, BANK, UDHAAR or POINTS."));
        }

        return Result<Refund>.Success(new Refund(returnId, amount, method));
    }

    /// <summary>Approves a PENDING refund for processing (the A03 review step).</summary>
    public Result Approve()
    {
        if (Status != Pending)
        {
            return Result.Failure(Errors.Validation(
                $"Only a PENDING refund can be approved (current status: {Status})."));
        }

        Status = Approved;
        return Result.Success();
    }

    /// <summary>Marks an APPROVED refund processed and stamps when it was paid.</summary>
    public Result Process(DateTimeOffset processedAt)
    {
        if (Status != Approved)
        {
            return Result.Failure(Errors.Validation(
                $"Only an APPROVED refund can be processed (current status: {Status})."));
        }

        Status = Processed;
        ProcessedAt = processedAt;
        return Result.Success();
    }

    /// <summary>Marks a PENDING or APPROVED refund failed (payment rejected).</summary>
    public Result Fail()
    {
        if (Status is not (Pending or Approved))
        {
            return Result.Failure(Errors.Validation(
                $"Only a PENDING or APPROVED refund can be marked failed " +
                $"(current status: {Status})."));
        }

        Status = Failed;
        return Result.Success();
    }
}
