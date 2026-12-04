using Anaya.Identity.Application.Commands.Tenants;
using Anaya.Identity.Application.Dtos;
using Anaya.Identity.Application.Queries.Tenants;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Identity.Api.Controllers;

/// <summary>
/// Tenants. Create is the signup endpoint (anonymous): it creates the tenant,
/// its organisation, the seeded permissions and roles, and the first admin user
/// in one transaction. Everything else needs identity.tenants.manage.
/// </summary>
public sealed class TenantsController : ApiControllerBase
{
    private readonly ISender _sender;

    public TenantsController(ISender sender)
    {
        _sender = sender;
    }

    public sealed record CreateTenantRequest(
        string Code,
        string Name,
        string? Subdomain,
        string? LegalName,
        string? Gstin,
        string? Pan,
        string AdminEmail,
        string AdminFullName);

    public sealed record UpdateTenantRequest(string Name, string? Subdomain);

    [HttpPost]
    [AllowAnonymous]
    public async Task<ActionResult<TenantDto>> Create([FromBody] CreateTenantRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new CreateTenantCommand(
            request.Code, request.Name, request.Subdomain,
            request.LegalName, request.Gstin, request.Pan,
            request.AdminEmail, request.AdminFullName), ct);
        if (result.IsFailure)
        {
            return ToActionResult(result);
        }

        return CreatedAtAction(nameof(Get), new { id = result.Value!.Id }, result.Value);
    }

    [HttpGet("{id:guid}")]
    [RequirePermission("identity.tenants.manage")]
    public async Task<ActionResult<TenantDto>> Get(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new GetTenantQuery(id), ct);
        return ToActionResult(result);
    }

    [HttpGet]
    [RequirePermission("identity.tenants.manage")]
    public async Task<ActionResult<PagedResult<TenantDto>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken ct = default)
    {
        var result = await _sender.Send(new ListTenantsQuery(new PaginationParams(page, pageSize)), ct);
        return ToActionResult(result);
    }

    [HttpPut("{id:guid}")]
    [RequirePermission("identity.tenants.manage")]
    public async Task<ActionResult<TenantDto>> Update(Guid id, [FromBody] UpdateTenantRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new UpdateTenantCommand(id, request.Name, request.Subdomain), ct);
        return ToActionResult(result);
    }
}
