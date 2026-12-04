using Anaya.Shared.Kernel;

namespace Anaya.Identity.Domain;

/// <summary>One thing a role is allowed to do, in one module.</summary>
public sealed class Permission : IAuditable
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public string Code { get; private set; } = string.Empty;
    public string Name { get; private set; } = string.Empty;
    public string? Module { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // EF Core.
    private Permission()
    {
    }

    private Permission(Guid tenantId, string code, string name, string? module)
    {
        Id = Guid.NewGuid();
        TenantId = tenantId;
        Code = code;
        Name = name;
        Module = module;
    }

    public static Result<Permission> Create(Guid tenantId, string code, string name, string? module)
    {
        if (tenantId == Guid.Empty)
        {
            return Result<Permission>.Failure(Errors.Validation("TenantId is required."));
        }

        if (string.IsNullOrWhiteSpace(code))
        {
            return Result<Permission>.Failure(Errors.Validation("Permission code is required."));
        }

        if (string.IsNullOrWhiteSpace(name))
        {
            return Result<Permission>.Failure(Errors.Validation("Permission name is required."));
        }

        return Result<Permission>.Success(new Permission(tenantId, code.Trim(), name.Trim(), BlankToNull(module)));
    }

    public Result Update(string name, string? module)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return Result.Failure(Errors.Validation("Permission name is required."));
        }

        Name = name.Trim();
        Module = BlankToNull(module);
        return Result.Success();
    }

    private static string? BlankToNull(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
