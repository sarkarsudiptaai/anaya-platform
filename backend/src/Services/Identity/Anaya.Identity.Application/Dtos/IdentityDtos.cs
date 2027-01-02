using Anaya.Identity.Domain;

namespace Anaya.Identity.Application.Dtos;

public sealed record TenantDto(Guid Id, string Code, string Name, string? Subdomain, string Status,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, int Version,
    // Signup-only provisioning honesty (PROV-2): set on the create response,
    // null on plain reads. Invite delivery has no provider yet — the admin
    // links by email on first OAuth login; never claim an invite was sent.
    string? InviteDelivery = null, string? LoginLinking = null,
    IReadOnlyList<string>? SeededDefaults = null)
{
    public static TenantDto From(Tenant t) =>
        new(t.Id, t.Code, t.Name, t.Subdomain, t.Status, t.CreatedAt, t.UpdatedAt, t.Version);
}

public sealed record OrganisationDto(Guid Id, string? LegalName, string? Gstin, string? Pan, string Status,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, int Version)
{
    public static OrganisationDto From(Organisation o) =>
        new(o.Id, o.LegalName, o.Gstin, o.Pan, o.Status, o.CreatedAt, o.UpdatedAt, o.Version);
}

public sealed record RegionDto(Guid Id, Guid OrganisationId, string Code, string Name,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, int Version)
{
    public static RegionDto From(Region r) =>
        new(r.Id, r.OrganisationId, r.Code, r.Name, r.CreatedAt, r.UpdatedAt, r.Version);
}

public sealed record StoreDto(Guid Id, Guid? RegionId, string Code, string Name, string StoreType, string Status,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, int Version)
{
    public static StoreDto From(Store s) =>
        new(s.Id, s.RegionId, s.Code, s.Name, s.StoreTypeValue, s.Status, s.CreatedAt, s.UpdatedAt, s.Version);
}

public sealed record RegisterDto(Guid Id, Guid StoreId, string Code, string Name, decimal OpeningCash, string Status,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, int Version)
{
    public static RegisterDto From(Register r) =>
        new(r.Id, r.StoreId, r.Code, r.Name, r.OpeningCash, r.Status, r.CreatedAt, r.UpdatedAt, r.Version);
}

public sealed record UserDto(Guid Id, string Email, string? FullName, string? Phone, string Status,
    IReadOnlyList<string> Roles, IReadOnlyList<string> Permissions,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, int Version)
{
    public static UserDto From(User u, IReadOnlyList<string>? roles = null,
        IReadOnlyList<string>? permissions = null) =>
        new(u.Id, u.Email, u.FullName, u.Phone, u.Status,
            roles ?? Array.Empty<string>(), permissions ?? Array.Empty<string>(),
            u.CreatedAt, u.UpdatedAt, u.Version);
}

public sealed record RoleDto(Guid Id, string Code, string Name, string? Description,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, int Version)
{
    public static RoleDto From(Role r) =>
        new(r.Id, r.Code, r.Name, r.Description, r.CreatedAt, r.UpdatedAt, r.Version);
}

public sealed record PermissionDto(Guid Id, string Code, string Name, string? Module,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, int Version)
{
    public static PermissionDto From(Permission p) =>
        new(p.Id, p.Code, p.Name, p.Module, p.CreatedAt, p.UpdatedAt, p.Version);
}

public sealed record ApprovalLimitDto(Guid Id, Guid RoleId, string DocumentType, decimal? MaxAmount,
    bool RequiresChecker, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, int Version)
{
    public static ApprovalLimitDto From(ApprovalLimit a) =>
        new(a.Id, a.RoleId, a.DocumentType, a.MaxAmount, a.RequiresChecker,
            a.CreatedAt, a.UpdatedAt, a.Version);
}

public sealed record AuthResponse(string AccessToken, string RefreshToken, int ExpiresInSeconds,
    Guid UserId, Guid TenantId, IReadOnlyList<string> Roles, IReadOnlyList<string> Permissions);
