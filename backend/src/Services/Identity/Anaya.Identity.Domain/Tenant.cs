using Anaya.Shared.Kernel;

namespace Anaya.Identity.Domain;

/// <summary>
/// One customer business on the platform; each tenant gets its own data.
/// The row IS the tenant, so it has no TenantId of its own.
/// </summary>
public sealed class Tenant : IHasCreatedAt
{
    public const string Active = "ACTIVE";
    public const string Suspended = "SUSPENDED";
    public const string Trial = "TRIAL";

    public Guid Id { get; private set; }
    public string Code { get; private set; } = string.Empty;
    public string Name { get; private set; } = string.Empty;
    public string? Subdomain { get; private set; }

    /// <summary>
    /// New tenants start as TRIAL: the CreateTenant command (signup) carries no
    /// status field, and TRIAL is the only status that makes sense for a signup.
    /// </summary>
    public string Status { get; private set; } = Trial;

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // EF Core.
    private Tenant()
    {
    }

    private Tenant(string code, string name, string? subdomain)
    {
        Id = Guid.NewGuid();
        Code = code;
        Name = name;
        Subdomain = subdomain;
        Status = Trial;
    }

    public static Result<Tenant> Create(string code, string name, string? subdomain)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            return Result<Tenant>.Failure(Errors.Validation("Tenant code is required."));
        }

        if (string.IsNullOrWhiteSpace(name))
        {
            return Result<Tenant>.Failure(Errors.Validation("Tenant name is required."));
        }

        return Result<Tenant>.Success(new Tenant(code.Trim(), name.Trim(), BlankToNull(subdomain)));
    }

    public Result Update(string name, string? subdomain)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return Result.Failure(Errors.Validation("Tenant name is required."));
        }

        Name = name.Trim();
        Subdomain = BlankToNull(subdomain);
        return Result.Success();
    }

    public void Suspend()
    {
        Status = Suspended;
    }

    public void Activate()
    {
        Status = Active;
    }

    private static string? BlankToNull(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
