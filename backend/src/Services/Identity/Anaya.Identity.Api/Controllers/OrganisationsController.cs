using Anaya.Identity.Application.Commands.Organisations;
using Anaya.Identity.Application.Dtos;
using Anaya.Identity.Application.Queries.Organisations;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Identity.Api.Controllers;

/// <summary>
/// Organisations (the legal company behind a tenant). There is no dedicated
/// identity.organisations.* permission code in the v1 catalog, so these
/// endpoints use identity.tenants.manage — the organisation is part of tenant
/// setup, created alongside the tenant at signup.
/// </summary>
[RequirePermission("identity.tenants.manage")]
public sealed class OrganisationsController : ApiControllerBase
{
    private readonly ISender _sender;

    public OrganisationsController(ISender sender)
    {
        _sender = sender;
    }

    public sealed record CreateOrganisationRequest(string? LegalName, string? Gstin, string? Pan);

    public sealed record UpdateOrganisationRequest(string? LegalName, string? Gstin, string? Pan);

    [HttpPost]
    public async Task<ActionResult<OrganisationDto>> Create([FromBody] CreateOrganisationRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new CreateOrganisationCommand(request.LegalName, request.Gstin, request.Pan), ct);
        if (result.IsFailure)
        {
            return ToActionResult(result);
        }

        return CreatedAtAction(nameof(Get), new { id = result.Value!.Id }, result.Value);
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<OrganisationDto>> Get(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new GetOrganisationQuery(id), ct);
        return ToActionResult(result);
    }

    [HttpGet]
    public async Task<ActionResult<PagedResult<OrganisationDto>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken ct = default)
    {
        var result = await _sender.Send(new ListOrganisationsQuery(new PaginationParams(page, pageSize)), ct);
        return ToActionResult(result);
    }

    [HttpPut("{id:guid}")]
    public async Task<ActionResult<OrganisationDto>> Update(Guid id, [FromBody] UpdateOrganisationRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new UpdateOrganisationCommand(id, request.LegalName, request.Gstin, request.Pan), ct);
        return ToActionResult(result);
    }
}
