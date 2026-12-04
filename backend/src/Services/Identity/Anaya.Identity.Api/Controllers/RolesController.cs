using Anaya.Identity.Application.Commands.Roles;
using Anaya.Identity.Application.Dtos;
using Anaya.Identity.Application.Queries.Roles;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Identity.Api.Controllers;

/// <summary>
/// Roles. All endpoints need identity.roles.manage. Removing a permission from
/// a role is done by re-setting the role's permission list without it (there is
/// no separate remove-permission command); deactivation replaces deletion for roles.
/// </summary>
[RequirePermission("identity.roles.manage")]
public sealed class RolesController : ApiControllerBase
{
    private readonly ISender _sender;

    public RolesController(ISender sender)
    {
        _sender = sender;
    }

    public sealed record CreateRoleRequest(string Code, string Name, string? Description);

    public sealed record UpdateRoleRequest(string Name, string? Description);

    public sealed record SetRolePermissionsRequest(IReadOnlyList<Guid> PermissionIds);

    [HttpPost]
    public async Task<ActionResult<RoleDto>> Create([FromBody] CreateRoleRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new CreateRoleCommand(request.Code, request.Name, request.Description), ct);
        if (result.IsFailure)
        {
            return ToActionResult(result);
        }

        return CreatedAtAction(nameof(Get), new { id = result.Value!.Id }, result.Value);
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<RoleDto>> Get(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new GetRoleQuery(id), ct);
        return ToActionResult(result);
    }

    [HttpGet]
    public async Task<ActionResult<PagedResult<RoleDto>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken ct = default)
    {
        var result = await _sender.Send(new ListRolesQuery(new PaginationParams(page, pageSize)), ct);
        return ToActionResult(result);
    }

    [HttpPut("{id:guid}")]
    public async Task<ActionResult<RoleDto>> Update(Guid id, [FromBody] UpdateRoleRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new UpdateRoleCommand(id, request.Name, request.Description), ct);
        return ToActionResult(result);
    }

    [HttpGet("{id:guid}/permissions")]
    public async Task<ActionResult<IReadOnlyList<PermissionDto>>> GetPermissions(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new GetRolePermissionsQuery(id), ct);
        return ToActionResult(result);
    }

    [HttpPut("{id:guid}/permissions")]
    public async Task<ActionResult> SetPermissions(Guid id, [FromBody] SetRolePermissionsRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new SetRolePermissionsCommand(id, request.PermissionIds), ct);
        return ToActionResult(result);
    }
}
