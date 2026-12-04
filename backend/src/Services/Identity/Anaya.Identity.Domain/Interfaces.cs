namespace Anaya.Identity.Domain;

/// <summary>Every row belongs to one tenant.</summary>
public interface IHasTenant
{
    Guid TenantId { get; set; }
}

/// <summary>Creation timestamp, set by the DbContext on insert.</summary>
public interface IHasCreatedAt
{
    DateTimeOffset CreatedAt { get; set; }
}

/// <summary>
/// Standard audit columns (see CONVENTIONS.md in the backend framework).
/// Junction rows (RolePermission, UserRole, UserStore) and RefreshToken are the
/// exceptions: their DDL has only created_at, so they implement
/// <see cref="IHasTenant"/> and <see cref="IHasCreatedAt"/> only.
/// Tenant is the other exception: the row IS the tenant, so it implements
/// <see cref="IHasCreatedAt"/> only, with plain UpdatedAt/CreatedBy/UpdatedBy/
/// Version properties (no TenantId of its own).
/// </summary>
public interface IAuditable : IHasTenant, IHasCreatedAt
{
    DateTimeOffset UpdatedAt { get; set; }
    Guid? CreatedBy { get; set; }
    Guid? UpdatedBy { get; set; }
    int Version { get; set; }
}
