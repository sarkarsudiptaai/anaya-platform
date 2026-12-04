using Anaya.Shared.Kernel;

namespace Anaya.Orders.Domain;

/// <summary>
/// A sales channel an order can come through (POS, B2B, OMS, marketplace).
/// Code is globally unique per the DDL (`code text NOT NULL UNIQUE` — not
/// per tenant, unlike Warehouse's code). Structure only — no seed rows; the
/// channel codes are confirmed at setup.
/// </summary>
public sealed class Channel : IAuditable
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public string Code { get; private set; } = string.Empty;
    public string Name { get; private set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // EF Core.
    private Channel()
    {
    }

    private Channel(string code, string name)
    {
        Id = Guid.NewGuid();
        Code = code;
        Name = name;
    }

    public static Result<Channel> Create(string code, string name)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            return Result<Channel>.Failure(Errors.Validation("Code is required."));
        }

        if (string.IsNullOrWhiteSpace(name))
        {
            return Result<Channel>.Failure(Errors.Validation("Name is required."));
        }

        return Result<Channel>.Success(new Channel(code.Trim(), name.Trim()));
    }

    /// <summary>Only the name is updatable — the code is the channel's identity.</summary>
    public Result Update(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return Result.Failure(Errors.Validation("Name is required."));
        }

        Name = name.Trim();
        return Result.Success();
    }
}
