using Anaya.Shared.Kernel;

namespace Anaya.Identity.Domain;

/// <summary>A till or point-of-sale register inside a store.</summary>
public sealed class Register : IAuditable
{
    public const string Active = "ACTIVE";
    public const string Inactive = "INACTIVE";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid StoreId { get; private set; }
    public string Code { get; private set; } = string.Empty;
    public string Name { get; private set; } = string.Empty;
    public decimal OpeningCash { get; private set; }
    public string Status { get; private set; } = Active;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // EF Core.
    private Register()
    {
    }

    private Register(Guid tenantId, Guid storeId, string code, string name, decimal openingCash)
    {
        Id = Guid.NewGuid();
        TenantId = tenantId;
        StoreId = storeId;
        Code = code;
        Name = name;
        OpeningCash = openingCash;
        Status = Active;
    }

    public static Result<Register> Create(Guid tenantId, Guid storeId, string code, string name, decimal openingCash)
    {
        if (tenantId == Guid.Empty)
        {
            return Result<Register>.Failure(Errors.Validation("TenantId is required."));
        }

        if (storeId == Guid.Empty)
        {
            return Result<Register>.Failure(Errors.Validation("StoreId is required."));
        }

        if (string.IsNullOrWhiteSpace(code))
        {
            return Result<Register>.Failure(Errors.Validation("Register code is required."));
        }

        if (string.IsNullOrWhiteSpace(name))
        {
            return Result<Register>.Failure(Errors.Validation("Register name is required."));
        }

        if (openingCash < 0)
        {
            return Result<Register>.Failure(Errors.Validation("OpeningCash cannot be negative."));
        }

        return Result<Register>.Success(new Register(tenantId, storeId, code.Trim(), name.Trim(), openingCash));
    }

    public Result Update(string name, decimal openingCash)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return Result.Failure(Errors.Validation("Register name is required."));
        }

        if (openingCash < 0)
        {
            return Result.Failure(Errors.Validation("OpeningCash cannot be negative."));
        }

        Name = name.Trim();
        OpeningCash = openingCash;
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
}
