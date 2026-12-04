using Anaya.Shared.Kernel;

namespace Anaya.Identity.Domain;

/// <summary>Which stores a user is allowed to work in. UNIQUE (user_id, store_id).</summary>
public sealed class UserStore : IHasTenant, IHasCreatedAt
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid UserId { get; private set; }
    public Guid StoreId { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }

    // EF Core.
    private UserStore()
    {
    }

    private UserStore(Guid tenantId, Guid userId, Guid storeId)
    {
        Id = Guid.NewGuid();
        TenantId = tenantId;
        UserId = userId;
        StoreId = storeId;
    }

    public static Result<UserStore> Create(Guid tenantId, Guid userId, Guid storeId)
    {
        if (tenantId == Guid.Empty)
        {
            return Result<UserStore>.Failure(Errors.Validation("TenantId is required."));
        }

        if (userId == Guid.Empty)
        {
            return Result<UserStore>.Failure(Errors.Validation("UserId is required."));
        }

        if (storeId == Guid.Empty)
        {
            return Result<UserStore>.Failure(Errors.Validation("StoreId is required."));
        }

        return Result<UserStore>.Success(new UserStore(tenantId, userId, storeId));
    }
}
