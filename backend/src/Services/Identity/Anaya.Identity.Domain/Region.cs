using Anaya.Shared.Kernel;

namespace Anaya.Identity.Domain;

/// <summary>A geographic grouping of stores under one organisation.</summary>
public sealed class Region : IAuditable
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid OrganisationId { get; private set; }
    public string Code { get; private set; } = string.Empty;
    public string Name { get; private set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // EF Core.
    private Region()
    {
    }

    private Region(Guid tenantId, Guid organisationId, string code, string name)
    {
        Id = Guid.NewGuid();
        TenantId = tenantId;
        OrganisationId = organisationId;
        Code = code;
        Name = name;
    }

    public static Result<Region> Create(Guid tenantId, Guid organisationId, string code, string name)
    {
        if (tenantId == Guid.Empty)
        {
            return Result<Region>.Failure(Errors.Validation("TenantId is required."));
        }

        if (organisationId == Guid.Empty)
        {
            return Result<Region>.Failure(Errors.Validation("OrganisationId is required."));
        }

        if (string.IsNullOrWhiteSpace(code))
        {
            return Result<Region>.Failure(Errors.Validation("Region code is required."));
        }

        if (string.IsNullOrWhiteSpace(name))
        {
            return Result<Region>.Failure(Errors.Validation("Region name is required."));
        }

        return Result<Region>.Success(new Region(tenantId, organisationId, code.Trim(), name.Trim()));
    }

    public Result Update(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return Result.Failure(Errors.Validation("Region name is required."));
        }

        Name = name.Trim();
        return Result.Success();
    }
}
