using Anaya.Identity.Application.Cqrs;
using Anaya.Identity.Application.Dtos;
using Anaya.Identity.Application.Repositories;
using Anaya.Identity.Domain;
using Anaya.Shared.Kernel;
using MediatR;

namespace Anaya.Identity.Application.Commands.Tenants;

/// <summary>Tenant lifecycle (2027-01-02 provisioning slice): activate/suspend
/// own tenant, and idempotent permission-catalog sync for existing tenants so
/// new catalog codes reach OWNER without manual re-seed scripts.</summary>
public sealed record SetTenantStatusCommand(bool Activate) : ICommand<TenantDto>;

public sealed class SetTenantStatusCommandHandler(
    IRepository<Tenant> tenants, ITenantProvider tenant, IUnitOfWork uow)
    : IRequestHandler<SetTenantStatusCommand, Result<TenantDto>>
{
    public async Task<Result<TenantDto>> Handle(SetTenantStatusCommand cmd, CancellationToken ct)
    {
        var row = await tenants.GetByIdAsync(tenant.TenantId, ct);
        if (row is null) return Result<TenantDto>.Failure(Errors.NotFound("Tenant"));
        if (cmd.Activate) row.Activate(); else row.Suspend();
        await uow.SaveChangesAsync(ct);
        return Result<TenantDto>.Success(TenantDto.From(row));
    }
}

public sealed record SyncPermissionsResult(int Added, int Total);

public sealed record SyncPermissionsCommand : ICommand<SyncPermissionsResult>;

public sealed class SyncPermissionsCommandHandler(
    IRepository<Permission> permissions,
    IRepository<Role> roles,
    IRepository<RolePermission> rolePermissions,
    ITenantProvider tenant,
    IUnitOfWork uow)
    : IRequestHandler<SyncPermissionsCommand, Result<SyncPermissionsResult>>
{
    public async Task<Result<SyncPermissionsResult>> Handle(SyncPermissionsCommand cmd, CancellationToken ct)
    {
        var paging = new PaginationParams(1, 500);
        var existing = (await permissions.ListAsync(null, paging, ct)).Items;
        var byCode = existing.ToDictionary(p => p.Code, p => p);
        var added = 0;
        foreach (var code in PermissionCatalog.All)
        {
            if (byCode.ContainsKey(code)) continue;
            var permission = Permission.Create(tenant.TenantId, code,
                PermissionCatalog.DisplayNameFor(code), PermissionCatalog.ModuleFor(code)).Value!;
            permissions.Add(permission);
            byCode[code] = permission;
            added++;
        }
        // OWNER always carries the full catalog.
        var owner = (await roles.ListAsync(r => r.Code == PermissionCatalog.OwnerCode, paging, ct))
            .Items.FirstOrDefault();
        if (owner is not null)
        {
            var links = (await rolePermissions.ListAsync(rp => rp.RoleId == owner.Id, paging, ct)).Items;
            var linked = links.Select(l => l.PermissionId).ToHashSet();
            foreach (var permission in byCode.Values)
            {
                if (linked.Contains(permission.Id)) continue;
                rolePermissions.Add(RolePermission.Create(tenant.TenantId, owner.Id, permission.Id).Value!);
            }
        }
        await uow.SaveChangesAsync(ct);
        return Result<SyncPermissionsResult>.Success(new SyncPermissionsResult(added, byCode.Count));
    }
}
