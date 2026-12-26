using Anaya.Shared.Kernel;

namespace Anaya.Warehouse.Domain;

/// <summary>
/// Storage location inside a warehouse, grouped by zone, where stock is kept.
/// Code is unique per (tenant, warehouse) and immutable once created. Capacity
/// is a planning figure (same unit as the quantities stored there); it is not
/// enforced against stock — Inventory owns quantities, this service owns the
/// locations. A location referenced by any putaway or pick line cannot be
/// deleted.
/// </summary>
public sealed class StorageLocation : IAuditable
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid WarehouseId { get; private set; }
    public string Code { get; private set; } = string.Empty;
    public string? Zone { get; private set; }
    // Slice C bin hierarchy: ZONE > AISLE > RACK > SHELF > BIN.
    public Guid? ParentLocationId { get; private set; }
    public string Kind { get; private set; } = Bin;
    public const string ZoneKind = "ZONE";
    public const string Aisle = "AISLE";
    public const string Rack = "RACK";
    public const string Shelf = "SHELF";
    public const string Bin = "BIN";
    public static readonly string[] Kinds = { ZoneKind, Aisle, Rack, Shelf, Bin };
    public decimal? Capacity { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // EF Core.
    private StorageLocation()
    {
    }

    private StorageLocation(Guid warehouseId, string code, string? zone, decimal? capacity,
        Guid? parentLocationId = null, string? kind = null)
    {
        Id = Guid.NewGuid();
        WarehouseId = warehouseId;
        Code = code;
        Zone = zone;
        Capacity = capacity;
        ParentLocationId = parentLocationId;
        Kind = NormaliseKind(kind);
    }

    public static string NormaliseKind(string? kind) =>
        string.IsNullOrWhiteSpace(kind) ? Bin : kind.Trim().ToUpperInvariant();

    public static bool IsValidKind(string? kind) =>
        Kinds.Contains(NormaliseKind(kind));

    public static Result<StorageLocation> Create(Guid warehouseId, string code, string? zone,
        decimal? capacity, Guid? parentLocationId = null, string? kind = null)
    {
        if (warehouseId == Guid.Empty)
        {
            return Result<StorageLocation>.Failure(Errors.Validation("WarehouseId is required."));
        }

        if (string.IsNullOrWhiteSpace(code))
        {
            return Result<StorageLocation>.Failure(Errors.Validation("Code is required."));
        }

        if (capacity.HasValue && capacity.Value <= 0)
        {
            return Result<StorageLocation>.Failure(Errors.Validation(
                "Capacity must be greater than zero when given."));
        }

        if (!IsValidKind(kind))
        {
            return Result<StorageLocation>.Failure(Errors.Validation(
                "Kind must be ZONE, AISLE, RACK, SHELF or BIN."));
        }

        return Result<StorageLocation>.Success(new StorageLocation(warehouseId, code.Trim(),
            string.IsNullOrWhiteSpace(zone) ? null : zone.Trim(), capacity,
            parentLocationId, kind));
    }

    /// <summary>Code and warehouse are the immutable identity; only zone and capacity change.</summary>
    public Result Update(string? zone, decimal? capacity)
    {
        if (capacity.HasValue && capacity.Value <= 0)
        {
            return Result.Failure(Errors.Validation(
                "Capacity must be greater than zero when given."));
        }

        Zone = string.IsNullOrWhiteSpace(zone) ? null : zone.Trim();
        Capacity = capacity;
        return Result.Success();
    }

    /// <summary>Slice C: reparent / reclassify. Cycle + same-warehouse
    /// checks live in the command handler (needs the repository).</summary>
    public Result SetParent(Guid? parentLocationId, string? kind)
    {
        if (parentLocationId == Id)
            return Result.Failure(Errors.Validation("A location cannot be its own parent."));
        if (!IsValidKind(kind))
            return Result.Failure(Errors.Validation(
                "Kind must be ZONE, AISLE, RACK, SHELF or BIN."));
        ParentLocationId = parentLocationId;
        Kind = NormaliseKind(kind);
        return Result.Success();
    }
}
