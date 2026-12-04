using Anaya.Shared.Kernel;

namespace Anaya.Identity.Domain;

/// <summary>A named job role that groups permissions together.</summary>
public sealed class Role : IAuditable
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public string Code { get; private set; } = string.Empty;
    public string Name { get; private set; } = string.Empty;
    public string? Description { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // EF Core.
    private Role()
    {
    }

    private Role(Guid tenantId, string code, string name, string? description)
    {
        Id = Guid.NewGuid();
        TenantId = tenantId;
        Code = code;
        Name = name;
        Description = description;
    }

    public static Result<Role> Create(Guid tenantId, string code, string name, string? description)
    {
        if (tenantId == Guid.Empty)
        {
            return Result<Role>.Failure(Errors.Validation("TenantId is required."));
        }

        if (string.IsNullOrWhiteSpace(code))
        {
            return Result<Role>.Failure(Errors.Validation("Role code is required."));
        }

        if (string.IsNullOrWhiteSpace(name))
        {
            return Result<Role>.Failure(Errors.Validation("Role name is required."));
        }

        return Result<Role>.Success(new Role(tenantId, code.Trim(), name.Trim(), BlankToNull(description)));
    }

    public Result Update(string name, string? description)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return Result.Failure(Errors.Validation("Role name is required."));
        }

        Name = name.Trim();
        Description = BlankToNull(description);
        return Result.Success();
    }

    private static string? BlankToNull(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
