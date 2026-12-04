using Anaya.Shared.Kernel;

namespace Anaya.Production.Domain;

/// <summary>
/// An order sent to a subcontractor to make goods against a work order.
/// Lifecycle: DRAFT → SENT → RECEIVED → CLOSED, or CANCELLED from DRAFT/SENT.
/// The subcontracted goods themselves come back through a production receipt
/// on the parent work order — this order tracks the commercial side only, it
/// never moves stock by itself.
/// </summary>
public sealed class SubcontractOrder : IAuditable
{
    public const string Draft = "DRAFT";
    public const string Sent = "SENT";
    public const string Received = "RECEIVED";
    public const string Closed = "CLOSED";
    public const string Cancelled = "CANCELLED";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid SubcontractorId { get; private set; }
    public Guid WoId { get; private set; }
    public decimal Qty { get; private set; }
    public string Status { get; private set; } = Draft;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // EF Core.
    private SubcontractOrder()
    {
    }

    private SubcontractOrder(Guid subcontractorId, Guid woId, decimal qty)
    {
        Id = Guid.NewGuid();
        SubcontractorId = subcontractorId;
        WoId = woId;
        Qty = qty;
    }

    public static Result<SubcontractOrder> Create(Guid subcontractorId, Guid woId, decimal qty)
    {
        if (subcontractorId == Guid.Empty)
        {
            return Result<SubcontractOrder>.Failure(Errors.Validation("SubcontractorId is required."));
        }

        if (woId == Guid.Empty)
        {
            return Result<SubcontractOrder>.Failure(Errors.Validation("WoId is required."));
        }

        if (qty <= 0)
        {
            return Result<SubcontractOrder>.Failure(Errors.Validation("Qty must be greater than zero."));
        }

        return Result<SubcontractOrder>.Success(new SubcontractOrder(subcontractorId, woId, qty));
    }

    public Result Send()
    {
        if (Status != Draft)
        {
            return Result.Failure(Errors.Validation($"Only a DRAFT subcontract order can be sent (current status: {Status})."));
        }

        Status = Sent;
        return Result.Success();
    }

    public Result MarkReceived()
    {
        if (Status != Sent)
        {
            return Result.Failure(Errors.Validation($"Only a SENT subcontract order can be marked received (current status: {Status})."));
        }

        Status = Received;
        return Result.Success();
    }

    public Result Close()
    {
        if (Status != Received)
        {
            return Result.Failure(Errors.Validation($"Only a RECEIVED subcontract order can be closed (current status: {Status})."));
        }

        Status = Closed;
        return Result.Success();
    }

    public Result Cancel()
    {
        if (Status is not (Draft or Sent))
        {
            return Result.Failure(Errors.Validation($"Only a DRAFT or SENT subcontract order can be cancelled (current status: {Status})."));
        }

        Status = Cancelled;
        return Result.Success();
    }
}
