namespace Anaya.Catalog.Domain;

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
/// SkuUomConversion is the one exception: its DDL has only created_at,
/// so it implements <see cref="IHasTenant"/> and <see cref="IHasCreatedAt"/> only.
/// </summary>
public interface IAuditable : IHasTenant, IHasCreatedAt
{
    DateTimeOffset UpdatedAt { get; set; }
    Guid? CreatedBy { get; set; }
    Guid? UpdatedBy { get; set; }
    int Version { get; set; }
}
