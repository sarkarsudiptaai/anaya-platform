using Anaya.Shared.Kernel;

namespace Anaya.Inventory.Domain;

/// <summary>
/// Product batch for traceability, with manufacturing and expiry dates where
/// the product needs them. One batch code per (tenant, SKU). A batch's status
/// moves ACTIVE → EXPIRED / RECALLED / DISPOSED; the three end states are
/// terminal. The <c>version</c> column is the plain audit version (DEFAULT 1)
/// — it carries no business meaning, so this entity implements
/// <c>IAuditable</c> normally (unlike Production's Bom, whose version IS the
/// bill version).
/// </summary>
public sealed class Batch : IAuditable
{
    public const string Active = "ACTIVE";
    public const string Expired = "EXPIRED";
    public const string Recalled = "RECALLED";
    public const string Disposed = "DISPOSED";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    /// <summary>References catalog.skus; no FK across services.</summary>
    public Guid SkuId { get; private set; }
    public string BatchCode { get; private set; } = string.Empty;
    public DateOnly? ManufacturingDate { get; private set; }
    public DateOnly? ExpiryDate { get; private set; }
    public string Status { get; private set; } = Active;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // EF Core.
    private Batch()
    {
    }

    private Batch(Guid skuId, string batchCode, DateOnly? manufacturingDate, DateOnly? expiryDate)
    {
        Id = Guid.NewGuid();
        SkuId = skuId;
        BatchCode = batchCode;
        ManufacturingDate = manufacturingDate;
        ExpiryDate = expiryDate;
    }

    public static Result<Batch> Create(Guid skuId, string batchCode,
        DateOnly? manufacturingDate, DateOnly? expiryDate)
    {
        if (skuId == Guid.Empty)
        {
            return Result<Batch>.Failure(Errors.Validation("SkuId is required."));
        }

        if (string.IsNullOrWhiteSpace(batchCode))
        {
            return Result<Batch>.Failure(Errors.Validation("BatchCode is required."));
        }

        if (manufacturingDate.HasValue && expiryDate.HasValue
            && expiryDate.Value < manufacturingDate.Value)
        {
            return Result<Batch>.Failure(Errors.Validation(
                "ExpiryDate must not be before ManufacturingDate."));
        }

        return Result<Batch>.Success(new Batch(skuId, batchCode.Trim(), manufacturingDate, expiryDate));
    }

    /// <summary>
    /// Moves a batch out of ACTIVE into an end state. End states are terminal:
    /// an expired, recalled or disposed batch never comes back.
    /// </summary>
    public Result MarkStatus(string status)
    {
        if (status is not (Expired or Recalled or Disposed))
        {
            return Result.Failure(Errors.Validation(
                "Batch status can only move to EXPIRED, RECALLED or DISPOSED."));
        }

        if (Status != Active)
        {
            return Result.Failure(Errors.Validation(
                $"Only an ACTIVE batch can change status (current status: {Status})."));
        }

        Status = status;
        return Result.Success();
    }
}
