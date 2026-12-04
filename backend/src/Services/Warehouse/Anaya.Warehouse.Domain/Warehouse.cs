using Anaya.Shared.Kernel;

namespace Anaya.Warehouse.Domain;

/// <summary>
/// Warehouse that holds stock for the stores it serves. A warehouse is a
/// master: code is unique per tenant and immutable once created (it is the
/// business key other records and people refer to). There is no status — a
/// warehouse that is no longer used is deleted, guarded by the handler when
/// storage locations, putaways or picks still reference it. Warehouse itself
/// holds no stock quantities — Inventory owns stock; this service owns where
/// the stock physically sits and the work of moving it there.
/// </summary>
public sealed class Warehouse : IAuditable
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public string Code { get; private set; } = string.Empty;
    public string Name { get; private set; } = string.Empty;
    /// <summary>References identity.stores; no FK across services. Null = serves no single store (central warehouse).</summary>
    public Guid? StoreId { get; private set; }
    public string? Address { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // EF Core.
    private Warehouse()
    {
    }

    private Warehouse(string code, string name, Guid? storeId, string? address)
    {
        Id = Guid.NewGuid();
        Code = code;
        Name = name;
        StoreId = storeId;
        Address = address;
    }

    public static Result<Warehouse> Create(string code, string name, Guid? storeId, string? address)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            return Result<Warehouse>.Failure(Errors.Validation("Code is required."));
        }

        if (string.IsNullOrWhiteSpace(name))
        {
            return Result<Warehouse>.Failure(Errors.Validation("Name is required."));
        }

        if (storeId.HasValue && storeId.Value == Guid.Empty)
        {
            return Result<Warehouse>.Failure(Errors.Validation("StoreId must not be empty when given."));
        }

        return Result<Warehouse>.Success(new Warehouse(code.Trim(), name.Trim(), storeId,
            string.IsNullOrWhiteSpace(address) ? null : address.Trim()));
    }

    /// <summary>Code is the immutable business key; only the descriptive fields change.</summary>
    public Result Update(string name, Guid? storeId, string? address)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return Result.Failure(Errors.Validation("Name is required."));
        }

        if (storeId.HasValue && storeId.Value == Guid.Empty)
        {
            return Result.Failure(Errors.Validation("StoreId must not be empty when given."));
        }

        Name = name.Trim();
        StoreId = storeId;
        Address = string.IsNullOrWhiteSpace(address) ? null : address.Trim();
        return Result.Success();
    }
}
