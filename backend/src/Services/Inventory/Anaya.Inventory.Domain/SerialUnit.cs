using Anaya.Shared.Kernel;

namespace Anaya.Inventory.Domain;

/// <summary>Slice C serial tracking: one row per physical serialised unit.
/// Serial is unique per tenant; status moves are explicit and auditable
/// via UpdatedAt/Version. Stock quantities stay in balances/ledger —
/// this register answers "where is serial X and what state is it in".</summary>
public sealed class SerialUnit : IAuditable
{
    public const string InStock = "IN_STOCK";
    public const string Reserved = "RESERVED";
    public const string Sold = "SOLD";
    public const string Returned = "RETURNED";
    public const string Quarantine = "QUARANTINE";
    public const string Scrapped = "SCRAPPED";
    public static readonly string[] Statuses =
        { InStock, Reserved, Sold, Returned, Quarantine, Scrapped };

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid SkuId { get; private set; }
    public string SerialNumber { get; private set; } = string.Empty;
    public Guid? StoreId { get; private set; }
    public Guid? BatchId { get; private set; }
    public Guid? LocationId { get; private set; }
    public string Status { get; private set; } = InStock;
    public string? Reference { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    private SerialUnit() { }

    public static Result<SerialUnit> Create(Guid skuId, string serialNumber,
        Guid? storeId, Guid? batchId, Guid? locationId, string? reference)
    {
        if (skuId == Guid.Empty)
            return Result<SerialUnit>.Failure(Errors.Validation("SkuId is required."));
        if (string.IsNullOrWhiteSpace(serialNumber))
            return Result<SerialUnit>.Failure(Errors.Validation("SerialNumber is required."));
        return Result<SerialUnit>.Success(new SerialUnit
        {
            Id = Guid.NewGuid(), SkuId = skuId,
            SerialNumber = serialNumber.Trim().ToUpperInvariant(),
            StoreId = storeId, BatchId = batchId, LocationId = locationId,
            Reference = string.IsNullOrWhiteSpace(reference) ? null : reference.Trim(),
        });
    }

    public Result Transition(string status, Guid? storeId, Guid? locationId,
        string? reference)
    {
        var next = (status ?? string.Empty).Trim().ToUpperInvariant();
        if (!Statuses.Contains(next))
            return Result.Failure(Errors.Validation(
                "Status must be IN_STOCK, RESERVED, SOLD, RETURNED, QUARANTINE or SCRAPPED."));
        if (Status == Scrapped && next != Scrapped)
            return Result.Failure(Errors.Conflict("A scrapped serial cannot return to stock."));
        if (Status == Sold && next is InStock or Reserved)
            return Result.Failure(Errors.Conflict(
                "A sold serial must come back as RETURNED first."));
        Status = next;
        if (storeId.HasValue) StoreId = storeId;
        if (locationId.HasValue) LocationId = locationId;
        if (!string.IsNullOrWhiteSpace(reference)) Reference = reference.Trim();
        return Result.Success();
    }
}
