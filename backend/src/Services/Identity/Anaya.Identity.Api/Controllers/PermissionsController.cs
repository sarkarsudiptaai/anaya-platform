using Anaya.Identity.Application.Dtos;
using Anaya.Identity.Application.Queries.Permissions;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Identity.Api.Controllers;

/// <summary>
/// Permissions. Read-only in v1: permission rows are seeded per tenant by the
/// CreateTenant command from the platform catalog. Needs
/// identity.permissions.manage.
/// </summary>
[RequirePermission("identity.permissions.manage")]
public sealed class PermissionsController : ApiControllerBase
{
    private readonly ISender _sender;

    public PermissionsController(ISender sender)
    {
        _sender = sender;
    }

    [HttpGet]
    public async Task<ActionResult<PagedResult<PermissionDto>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken ct = default)
    {
        var result = await _sender.Send(new ListPermissionsQuery(new PaginationParams(page, pageSize)), ct);
        return ToActionResult(result);
    }
}
