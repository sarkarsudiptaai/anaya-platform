using Anaya.Shared.Kernel;

namespace Anaya.Inventory.Domain;

/// <summary>
/// Slice 11 industry stock policies as config (S-E9.11): per-SKU (or tenant
/// default when SkuId is null) batch/serial tracking, pick policy
/// FEFO/FIFO/LIFO, expiry alert/block. Pharma/grocery switch policy by
/// config; enforcement points already exist (batch balances, FEFO, recall
/// quarantine Slice 8; serial capture at till Slice 6) — this makes the
/// policy explicit, queryable and the pick order deterministic.
/// </summary>
public sealed class SkuStockPolicy : IAuditable
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid? SkuId { get; private set; }
    public bool BatchTracked { get; private set; } = true;
    public bool SerialTracked { get; private set; }
    public string PickPolicy { get; private set; } = "FEFO"; // FEFO|FIFO|LIFO
    public int ExpiryAlertDays { get; private set; } = 30;
    public bool ExpiryBlockSale { get; private set; } = true;
    public bool RecallTraceEnabled { get; private set; } = true;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }
    private SkuStockPolicy() { }

    public static Result<SkuStockPolicy> Create(Guid? skuId, bool batchTracked, bool serialTracked,
        string? pickPolicy, int expiryAlertDays, bool expiryBlockSale, bool recallTraceEnabled)
    {
        var policy = string.IsNullOrWhiteSpace(pickPolicy) ? "FEFO" : pickPolicy.Trim().ToUpperInvariant();
        if (policy is not ("FEFO" or "FIFO" or "LIFO"))
            return Result<SkuStockPolicy>.Failure(Errors.Validation("PickPolicy must be FEFO, FIFO or LIFO."));
        if (expiryAlertDays is < 0 or > 365)
            return Result<SkuStockPolicy>.Failure(Errors.Validation("ExpiryAlertDays must be 0..365."));
        if (serialTracked && !batchTracked)
            return Result<SkuStockPolicy>.Failure(Errors.Validation(
                "Serial tracking requires batch tracking in this policy model (adopted)."));
        return Result<SkuStockPolicy>.Success(new SkuStockPolicy
        {
            SkuId = skuId, BatchTracked = batchTracked, SerialTracked = serialTracked,
            PickPolicy = policy, ExpiryAlertDays = expiryAlertDays,
            ExpiryBlockSale = expiryBlockSale, RecallTraceEnabled = recallTraceEnabled,
        });
    }

    public void UpdateFrom(SkuStockPolicy other)
    {
        BatchTracked = other.BatchTracked; SerialTracked = other.SerialTracked;
        PickPolicy = other.PickPolicy; ExpiryAlertDays = other.ExpiryAlertDays;
        ExpiryBlockSale = other.ExpiryBlockSale; RecallTraceEnabled = other.RecallTraceEnabled;
    }

    /// <summary>Sale gate: serial-tracked needs a serial; expired batch blocked
    /// when policy says so. Unknown batch on a batch-tracked SKU fails closed.</summary>
    public Result ValidateSale(string? serialNumber, DateOnly? batchExpiry, bool batchKnown, DateOnly today)
    {
        if (SerialTracked && string.IsNullOrWhiteSpace(serialNumber))
            return Result.Failure(Errors.Validation("Serial-tracked SKU requires a serial number at sale."));
        if (BatchTracked && !batchKnown)
            return Result.Failure(Errors.Validation("Batch-tracked SKU requires a known batch at sale."));
        if (ExpiryBlockSale && batchExpiry is { } expiry && expiry < today)
            return Result.Failure(Errors.Validation($"Batch expired {expiry}; sale blocked by stock policy."));
        return Result.Success();
    }
}

public static class PickPolicyEngine
{
    public sealed record BatchCandidate(Guid BatchId, string BatchCode, DateOnly? ExpiryDate,
        DateOnly? ManufacturingDate, decimal AvailableQty, string Status);

    /// <summary>Deterministic pick order. Expired/recalled/disposed batches are
    /// never picked. FEFO: earliest expiry first (no-expiry last); FIFO:
    /// earliest manufacture/creation first; LIFO: latest first.</summary>
    public static IReadOnlyList<BatchCandidate> Order(IEnumerable<BatchCandidate> batches, string pickPolicy, DateOnly today)
    {
        var sellable = batches.Where(b => b.Status == Batch.Active && b.AvailableQty > 0
            && (b.ExpiryDate is null || b.ExpiryDate >= today)).ToList();
        return pickPolicy.ToUpperInvariant() switch
        {
            "LIFO" => sellable.OrderByDescending(b => b.ManufacturingDate ?? DateOnly.MinValue)
                .ThenByDescending(b => b.BatchCode).ToList(),
            "FIFO" => sellable.OrderBy(b => b.ManufacturingDate ?? DateOnly.MaxValue)
                .ThenBy(b => b.BatchCode).ToList(),
            _ => sellable.OrderBy(b => b.ExpiryDate ?? DateOnly.MaxValue)
                .ThenBy(b => b.ManufacturingDate ?? DateOnly.MaxValue)
                .ThenBy(b => b.BatchCode).ToList(),
        };
    }

    public static IReadOnlyList<BatchCandidate> NearExpiry(IEnumerable<BatchCandidate> batches,
        int alertDays, DateOnly today) => batches
        .Where(b => b.Status == Batch.Active && b.ExpiryDate is { } e
            && e >= today && e <= today.AddDays(alertDays))
        .OrderBy(b => b.ExpiryDate).ToList();
}
