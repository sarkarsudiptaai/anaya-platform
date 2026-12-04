using Anaya.Shared.Kernel;

namespace Anaya.Returns.Domain;

/// <summary>
/// Replacement item given for a returned item, with any price difference owed
/// by either side. The difference is positive when the customer pays extra
/// (the replacement costs more) and negative when the customer is owed money
/// (the replacement costs less) — the sign is the direction, not an error.
/// Creating an exchange is what marks the return EXCHANGED. Exchanges are
/// audit records — never updated or deleted.
/// </summary>
public sealed class Exchange : IAuditable
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    /// <summary>References returns; in-service FK.</summary>
    public Guid ReturnId { get; private set; }
    /// <summary>References catalog.skus; no FK across services.</summary>
    public Guid NewSkuId { get; private set; }
    public decimal Qty { get; private set; }
    public decimal PriceDifference { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // EF Core.
    private Exchange()
    {
    }

    private Exchange(Guid returnId, Guid newSkuId, decimal qty, decimal priceDifference)
    {
        Id = Guid.NewGuid();
        ReturnId = returnId;
        NewSkuId = newSkuId;
        Qty = qty;
        PriceDifference = priceDifference;
    }

    public static Result<Exchange> Create(Guid returnId, Guid newSkuId, decimal qty,
        decimal priceDifference)
    {
        if (returnId == Guid.Empty)
        {
            return Result<Exchange>.Failure(Errors.Validation("ReturnId is required."));
        }

        if (newSkuId == Guid.Empty)
        {
            return Result<Exchange>.Failure(Errors.Validation("NewSkuId is required."));
        }

        if (qty <= 0)
        {
            return Result<Exchange>.Failure(Errors.Validation(
                "Qty must be greater than zero."));
        }

        return Result<Exchange>.Success(new Exchange(returnId, newSkuId, qty, priceDifference));
    }
}
