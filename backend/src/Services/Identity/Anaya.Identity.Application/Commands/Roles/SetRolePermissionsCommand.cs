using Anaya.Identity.Application.Cqrs;
using Anaya.Identity.Application.Repositories;
using Anaya.Identity.Domain;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Identity.Application.Commands.Roles;

/// <summary>
/// Replaces the permission set of a role. Outbox <c>IdentityRolePermissionsChanged</c>.
/// </summary>
public sealed record SetRolePermissionsCommand(Guid RoleId, IReadOnlyList<Guid> PermissionIds) : ICommand;

public sealed class SetRolePermissionsCommandValidator : AbstractValidator<SetRolePermissionsCommand>
{
    public SetRolePermissionsCommandValidator()
    {
        RuleFor(x => x.RoleId).NotEmpty();
        RuleForEach(x => x.PermissionIds).NotEmpty();
    }
}

public sealed class SetRolePermissionsCommandHandler : IRequestHandler<SetRolePermissionsCommand, Result>
{
    private readonly IRoleRepository _roles;
    private readonly IRepository<Permission> _permissions;
    private readonly IRepository<RolePermission> _rolePermissions;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public SetRolePermissionsCommandHandler(
        IRoleRepository roles,
        IRepository<Permission> permissions,
        IRepository<RolePermission> rolePermissions,
        IUnitOfWork uow,
        IOutboxWriter outbox,
        ITenantProvider tenant)
    {
        _roles = roles;
        _permissions = permissions;
        _rolePermissions = rolePermissions;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result> Handle(SetRolePermissionsCommand cmd, CancellationToken ct)
    {
        if (await _roles.GetByIdAsync(cmd.RoleId, ct) is null)
        {
            return Result.Failure(Errors.NotFound($"Role {cmd.RoleId}"));
        }

        foreach (var permissionId in cmd.PermissionIds)
        {
            if (await _permissions.GetByIdAsync(permissionId, ct) is null)
            {
                return Result.Failure(Errors.NotFound($"Permission {permissionId}"));
            }
        }

        var wanted = cmd.PermissionIds.ToHashSet();
        var existing = await _rolePermissions.ListAsync(
            rp => rp.RoleId == cmd.RoleId, new PaginationParams(1, 100), ct);
        var existingPermissionIds = existing.Items.Select(rp => rp.PermissionId).ToHashSet();

        foreach (var link in existing.Items.Where(rp => !wanted.Contains(rp.PermissionId)))
        {
            _rolePermissions.Remove(link);
        }

        foreach (var permissionId in wanted.Where(id => !existingPermissionIds.Contains(id)))
        {
            _rolePermissions.Add(RolePermission.Create(_tenant.TenantId, cmd.RoleId, permissionId).Value!);
        }

        await _outbox.AddAsync("Role", cmd.RoleId, nameof(IdentityRolePermissionsChanged),
            new IdentityRolePermissionsChanged(_tenant.TenantId, cmd.RoleId, DateTimeOffset.UtcNow), ct);
        await _uow.SaveChangesAsync(ct);
        return Result.Success();
    }
}
