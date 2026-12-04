using Anaya.Shared.Kernel;

namespace Anaya.Identity.Domain;

/// <summary>Which permissions belong to which role. Composite PK (role_id, permission_id).</summary>
public sealed class RolePermission : IHasTenant, IHasCreatedAt
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid RoleId { get; private set; }
    public Guid PermissionId { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }

    // EF Core.
    private RolePermission()
    {
    }

    private RolePermission(Guid tenantId, Guid roleId, Guid permissionId)
    {
        Id = Guid.NewGuid();
        TenantId = tenantId;
        RoleId = roleId;
        PermissionId = permissionId;
    }

    public static Result<RolePermission> Create(Guid tenantId, Guid roleId, Guid permissionId)
    {
        if (tenantId == Guid.Empty)
        {
            return Result<RolePermission>.Failure(Errors.Validation("TenantId is required."));
        }

        if (roleId == Guid.Empty)
        {
            return Result<RolePermission>.Failure(Errors.Validation("RoleId is required."));
        }

        if (permissionId == Guid.Empty)
        {
            return Result<RolePermission>.Failure(Errors.Validation("PermissionId is required."));
        }

        return Result<RolePermission>.Success(new RolePermission(tenantId, roleId, permissionId));
    }
}
