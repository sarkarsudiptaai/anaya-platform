using Anaya.Shared.Kernel;

namespace Anaya.Reporting.Domain;

/// <summary>
/// A user's or a role's dashboard definition (collection
/// <c>dashboards</c>). <see cref="OwnerType"/> is ROLE (shared by everyone
/// with that role — <see cref="OwnerId"/> is the role name) or USER
/// (personal — <see cref="OwnerId"/> is the user id). A dashboard is
/// deleted only by its owner: a USER dashboard by the user who created
/// it, a ROLE dashboard by any user holding <c>reporting.write</c> (the
/// permission is enforced at the Api layer). Dashboards delete freely —
/// they are presentation, not history.
/// </summary>
public sealed class Dashboard : IAuditable
{
    public const string Role = "ROLE";
    public const string User = "USER";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public string Name { get; private set; } = string.Empty;
    public string OwnerType { get; private set; } = Role;
    public string OwnerId { get; private set; } = string.Empty;
    public bool IsDefault { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // Mongo driver.
    private Dashboard()
    {
    }

    private Dashboard(Guid tenantId, string name, string ownerType, string ownerId,
        bool isDefault, Guid? createdBy)
    {
        Id = Guid.NewGuid();
        TenantId = tenantId;
        Name = name;
        OwnerType = ownerType;
        OwnerId = ownerId;
        IsDefault = isDefault;
        CreatedBy = createdBy;
    }

    public static Result<Dashboard> Create(Guid tenantId, string name, string ownerType,
        string ownerId, bool isDefault, Guid? createdBy)
    {
        if (tenantId == Guid.Empty)
        {
            return Result<Dashboard>.Failure(Errors.Validation("TenantId is required."));
        }

        if (string.IsNullOrWhiteSpace(name))
        {
            return Result<Dashboard>.Failure(Errors.Validation("Name is required."));
        }

        if (ownerType is not Role and not User)
        {
            return Result<Dashboard>.Failure(Errors.Validation(
                "OwnerType must be ROLE or USER."));
        }

        if (string.IsNullOrWhiteSpace(ownerId))
        {
            return Result<Dashboard>.Failure(Errors.Validation("OwnerId is required."));
        }

        return Result<Dashboard>.Success(new Dashboard(tenantId, name.Trim(),
            ownerType, ownerId.Trim(), isDefault, createdBy));
    }

    public Result Update(string name, bool isDefault)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return Result.Failure(Errors.Validation("Name is required."));
        }

        Name = name.Trim();
        IsDefault = isDefault;
        return Result.Success();
    }

    /// <summary>
    /// True when <paramref name="requestedBy"/> may change or delete this
    /// dashboard: the creator for a USER dashboard; anyone (the
    /// <c>reporting.write</c> permission is enforced at the Api layer) for
    /// a ROLE dashboard.
    /// </summary>
    public bool MayManage(Guid requestedBy) =>
        OwnerType == Role || CreatedBy == requestedBy;
}
