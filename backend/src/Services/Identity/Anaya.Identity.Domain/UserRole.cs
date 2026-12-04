using Anaya.Shared.Kernel;

namespace Anaya.Identity.Domain;

/// <summary>Which roles a user has. UNIQUE (user_id, role_id).</summary>
public sealed class UserRole : IHasTenant, IHasCreatedAt
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid UserId { get; private set; }
    public Guid RoleId { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }

    // EF Core.
    private UserRole()
    {
    }

    private UserRole(Guid tenantId, Guid userId, Guid roleId)
    {
        Id = Guid.NewGuid();
        TenantId = tenantId;
        UserId = userId;
        RoleId = roleId;
    }

    public static Result<UserRole> Create(Guid tenantId, Guid userId, Guid roleId)
    {
        if (tenantId == Guid.Empty)
        {
            return Result<UserRole>.Failure(Errors.Validation("TenantId is required."));
        }

        if (userId == Guid.Empty)
        {
            return Result<UserRole>.Failure(Errors.Validation("UserId is required."));
        }

        if (roleId == Guid.Empty)
        {
            return Result<UserRole>.Failure(Errors.Validation("RoleId is required."));
        }

        return Result<UserRole>.Success(new UserRole(tenantId, userId, roleId));
    }
}
