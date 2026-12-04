using Anaya.Identity.Application.Cqrs;
using Anaya.Identity.Application.Dtos;
using Anaya.Identity.Application.Repositories;
using Anaya.Identity.Domain;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Identity.Application.Commands.Tenants;

/// <summary>
/// Signup: creates a tenant in one transaction — Tenant + Organisation + the 38
/// seeded permissions + the four standard roles with their v1 mappings + the
/// first admin user (email only, no credential) + the OWNER role. Outbox
/// <c>IdentityTenantCreated</c>. New tenants start as TRIAL (the command carries
/// no status field). The admin's OAuth subject links to the admin user on first
/// login, by email match.
/// </summary>
public sealed record CreateTenantCommand(
    string Code,
    string Name,
    string? Subdomain,
    string? LegalName,
    string? Gstin,
    string? Pan,
    string AdminEmail,
    string AdminFullName) : ICommand<TenantDto>;

public sealed class CreateTenantCommandValidator : AbstractValidator<CreateTenantCommand>
{
    public CreateTenantCommandValidator()
    {
        RuleFor(x => x.Code).NotEmpty().MaximumLength(64);
        RuleFor(x => x.Name).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Subdomain).MaximumLength(64).When(x => x.Subdomain is not null);
        RuleFor(x => x.LegalName).MaximumLength(200).When(x => x.LegalName is not null);
        RuleFor(x => x.Gstin).MaximumLength(15).When(x => x.Gstin is not null);
        RuleFor(x => x.Pan).MaximumLength(10).When(x => x.Pan is not null);
        RuleFor(x => x.AdminEmail).NotEmpty().EmailAddress().MaximumLength(200);
        RuleFor(x => x.AdminFullName).NotEmpty().MaximumLength(200);
    }
}

public sealed class CreateTenantCommandHandler : IRequestHandler<CreateTenantCommand, Result<TenantDto>>
{
    private readonly IRepository<Tenant> _tenants;
    private readonly IRepository<Organisation> _organisations;
    private readonly IRepository<Permission> _permissions;
    private readonly IRepository<Role> _roles;
    private readonly IRepository<RolePermission> _rolePermissions;
    private readonly IUserRepository _users;
    private readonly IRepository<UserRole> _userRoles;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;

    public CreateTenantCommandHandler(
        IRepository<Tenant> tenants,
        IRepository<Organisation> organisations,
        IRepository<Permission> permissions,
        IRepository<Role> roles,
        IRepository<RolePermission> rolePermissions,
        IUserRepository users,
        IRepository<UserRole> userRoles,
        IUnitOfWork uow,
        IOutboxWriter outbox)
    {
        _tenants = tenants;
        _organisations = organisations;
        _permissions = permissions;
        _roles = roles;
        _rolePermissions = rolePermissions;
        _users = users;
        _userRoles = userRoles;
        _uow = uow;
        _outbox = outbox;
    }

    public async Task<Result<TenantDto>> Handle(CreateTenantCommand cmd, CancellationToken ct)
    {
        if (await _tenants.ExistsAsync(t => t.Code == cmd.Code, ct))
        {
            return Result<TenantDto>.Failure(Errors.Conflict($"Tenant code '{cmd.Code}' already exists."));
        }

        if (cmd.Subdomain is not null
            && await _tenants.ExistsAsync(t => t.Subdomain == cmd.Subdomain, ct))
        {
            return Result<TenantDto>.Failure(Errors.Conflict($"Subdomain '{cmd.Subdomain}' already exists."));
        }

        var tenantResult = Tenant.Create(cmd.Code, cmd.Name, cmd.Subdomain);
        if (tenantResult.IsFailure)
        {
            return Result<TenantDto>.Failure(tenantResult.Error!);
        }

        var tenant = tenantResult.Value!;

        var organisationResult = Organisation.Create(tenant.Id, cmd.LegalName, cmd.Gstin, cmd.Pan);
        if (organisationResult.IsFailure)
        {
            return Result<TenantDto>.Failure(organisationResult.Error!);
        }

        _tenants.Add(tenant);
        _organisations.Add(organisationResult.Value!);

        var permissionByCode = new Dictionary<string, Permission>();
        foreach (var code in PermissionCatalog.All)
        {
            var permissionResult = Permission.Create(tenant.Id, code,
                PermissionCatalog.DisplayNameFor(code), PermissionCatalog.ModuleFor(code));
            if (permissionResult.IsFailure)
            {
                return Result<TenantDto>.Failure(permissionResult.Error!);
            }

            var permission = permissionResult.Value!;
            permissionByCode[code] = permission;
            _permissions.Add(permission);
        }

        Role? ownerRole = null;
        foreach (var definition in PermissionCatalog.StandardRoles)
        {
            var roleResult = Role.Create(tenant.Id, definition.Code, definition.Name, null);
            if (roleResult.IsFailure)
            {
                return Result<TenantDto>.Failure(roleResult.Error!);
            }

            var role = roleResult.Value!;
            _roles.Add(role);
            if (definition.Code == PermissionCatalog.OwnerCode)
            {
                ownerRole = role;
            }

            foreach (var code in definition.Permissions)
            {
                var linkResult = RolePermission.Create(tenant.Id, role.Id, permissionByCode[code].Id);
                if (linkResult.IsFailure)
                {
                    return Result<TenantDto>.Failure(linkResult.Error!);
                }

                _rolePermissions.Add(linkResult.Value!);
            }
        }

        var userResult = User.Create(tenant.Id, cmd.AdminEmail, cmd.AdminFullName, null);
        if (userResult.IsFailure)
        {
            return Result<TenantDto>.Failure(userResult.Error!);
        }

        var user = userResult.Value!;
        _users.Add(user);

        _userRoles.Add(UserRole.Create(tenant.Id, user.Id, ownerRole!.Id).Value!);

        // Same SaveChanges as the rows: the event and the tenant commit or roll back together.
        await _outbox.AddAsync("Tenant", tenant.Id, nameof(IdentityTenantCreated),
            new IdentityTenantCreated(tenant.Id, tenant.Code, tenant.Name, DateTimeOffset.UtcNow), ct);

        try
        {
            await _uow.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (PostgresExceptionHelper.IsUniqueViolation(ex))
        {
            return Result<TenantDto>.Failure(Errors.Conflict($"Tenant code '{cmd.Code}' already exists."));
        }

        return Result<TenantDto>.Success(TenantDto.From(tenant));
    }
}
