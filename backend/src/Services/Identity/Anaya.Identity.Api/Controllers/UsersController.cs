using Anaya.Identity.Application.Commands.Users;
using Anaya.Identity.Application.Dtos;
using Anaya.Identity.Application.Queries.Users;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Identity.Api.Controllers;

/// <summary>
/// Users. All endpoints need identity.users.manage. Deactivation replaces
/// deletion; the only DELETE here removes a role from a user.
/// </summary>
[RequirePermission("identity.users.manage")]
public sealed class UsersController : ApiControllerBase
{
    private readonly ISender _sender;

    public UsersController(ISender sender)
    {
        _sender = sender;
    }

    public sealed record RegisterUserRequest(
        string Email,
        string? FullName,
        string? Phone,
        IReadOnlyList<Guid>? RoleIds);

    public sealed record UpdateUserRequest(string? FullName, string? Phone);

    public sealed record SetUserStoresRequest(IReadOnlyList<Guid> StoreIds);

    [HttpPost]
    public async Task<ActionResult<UserDto>> Create([FromBody] RegisterUserRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new RegisterUserCommand(
            request.Email, request.FullName, request.Phone, request.RoleIds), ct);
        if (result.IsFailure)
        {
            return ToActionResult(result);
        }

        return CreatedAtAction(nameof(Get), new { id = result.Value!.Id }, result.Value);
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<UserDto>> Get(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new GetUserQuery(id), ct);
        return ToActionResult(result);
    }

    [HttpGet]
    public async Task<ActionResult<PagedResult<UserDto>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20, [FromQuery] string? search = null,
        CancellationToken ct = default)
    {
        var result = await _sender.Send(new ListUsersQuery(new PaginationParams(page, pageSize), search), ct);
        return ToActionResult(result);
    }

    [HttpPut("{id:guid}")]
    public async Task<ActionResult<UserDto>> Update(Guid id, [FromBody] UpdateUserRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new UpdateUserCommand(id, request.FullName, request.Phone), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/deactivate")]
    public async Task<ActionResult> Deactivate(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new DeactivateUserCommand(id), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/reactivate")]
    public async Task<ActionResult> Reactivate(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new ReactivateUserCommand(id), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/roles/{roleId:guid}")]
    public async Task<ActionResult> AssignRole(Guid id, Guid roleId, CancellationToken ct)
    {
        var result = await _sender.Send(new AssignRoleToUserCommand(id, roleId), ct);
        return ToActionResult(result);
    }

    [HttpDelete("{id:guid}/roles/{roleId:guid}")]
    public async Task<ActionResult> RemoveRole(Guid id, Guid roleId, CancellationToken ct)
    {
        var result = await _sender.Send(new RemoveRoleFromUserCommand(id, roleId), ct);
        return ToActionResult(result);
    }

    [HttpPut("{id:guid}/stores")]
    public async Task<ActionResult> SetStores(Guid id, [FromBody] SetUserStoresRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new SetUserStoresCommand(id, request.StoreIds), ct);
        return ToActionResult(result);
    }
}
