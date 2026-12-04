namespace Anaya.Integration.Domain;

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
/// </summary>
public interface IAuditable : IHasTenant, IHasCreatedAt
{
    DateTimeOffset UpdatedAt { get; set; }
    Guid? CreatedBy { get; set; }
    Guid? UpdatedBy { get; set; }
    int Version { get; set; }
}
