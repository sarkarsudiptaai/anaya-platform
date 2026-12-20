using Anaya.Shared.Kernel;

namespace Anaya.Identity.Domain;

/// <summary>A head office, a retail store, or a warehouse.</summary>
public sealed class Store : IAuditable
{
    public const string Hq = "HQ";
    public const string StoreType = "STORE";
    public const string Warehouse = "WAREHOUSE";

    public const string Active = "ACTIVE";
    public const string Inactive = "INACTIVE";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid? RegionId { get; private set; }
    public string Code { get; private set; } = string.Empty;
    public string Name { get; private set; } = string.Empty;
    public string StoreTypeValue { get; private set; } = StoreType;
    public string Status { get; private set; } = Active;
    // Slice 13 (S-E14.9): K03 LFL needs open/close dates, K10 needs
    // selling area. Nullable: unknown stays unknown, never invented.
    public DateOnly? OpenedOn { get; private set; }
    public DateOnly? ClosedOn { get; private set; }
    public decimal? SellingAreaSqFt { get; private set; }

    public Result SetTradingProfile(DateOnly? openedOn, DateOnly? closedOn,
        decimal? sellingAreaSqFt)
    {
        if (openedOn is not null && closedOn is not null && closedOn < openedOn)
            return Result.Failure(Errors.Validation("ClosedOn cannot precede OpenedOn."));
        if (sellingAreaSqFt is <= 0)
            return Result.Failure(Errors.Validation("SellingAreaSqFt must be > 0 when set."));
        OpenedOn = openedOn; ClosedOn = closedOn; SellingAreaSqFt = sellingAreaSqFt;
        return Result.Success();
    }

    /// <summary>Comparable for LFL: open for the whole of both periods.</summary>
    public bool IsComparableFor(DateOnly priorStart, DateOnly currentEnd) =>
        OpenedOn is not null && OpenedOn <= priorStart
        && (ClosedOn is null || ClosedOn >= currentEnd);
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // EF Core.
    private Store()
    {
    }

    private Store(Guid tenantId, Guid? regionId, string code, string name, string storeType)
    {
        Id = Guid.NewGuid();
        TenantId = tenantId;
        RegionId = regionId;
        Code = code;
        Name = name;
        StoreTypeValue = storeType;
        Status = Active;
    }

    public static Result<Store> Create(Guid tenantId, Guid? regionId, string code, string name, string storeType)
    {
        if (tenantId == Guid.Empty)
        {
            return Result<Store>.Failure(Errors.Validation("TenantId is required."));
        }

        if (string.IsNullOrWhiteSpace(code))
        {
            return Result<Store>.Failure(Errors.Validation("Store code is required."));
        }

        if (string.IsNullOrWhiteSpace(name))
        {
            return Result<Store>.Failure(Errors.Validation("Store name is required."));
        }

        var normalized = NormalizeStoreType(storeType);
        if (normalized is null)
        {
            return Result<Store>.Failure(Errors.Validation("StoreType must be HQ, STORE or WAREHOUSE."));
        }

        return Result<Store>.Success(new Store(tenantId, regionId, code.Trim(), name.Trim(), normalized));
    }

    public Result Update(string name, Guid? regionId, string storeType)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return Result.Failure(Errors.Validation("Store name is required."));
        }

        var normalized = NormalizeStoreType(storeType);
        if (normalized is null)
        {
            return Result.Failure(Errors.Validation("StoreType must be HQ, STORE or WAREHOUSE."));
        }

        Name = name.Trim();
        RegionId = regionId;
        StoreTypeValue = normalized;
        return Result.Success();
    }

    public void Deactivate()
    {
        Status = Inactive;
    }

    public void Activate()
    {
        Status = Active;
    }

    private static string? NormalizeStoreType(string value)
    {
        var upper = value.Trim().ToUpperInvariant();
        return upper is Hq or StoreType or Warehouse ? upper : null;
    }
}
