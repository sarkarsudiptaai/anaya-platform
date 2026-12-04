using Anaya.Integration.Application;
using Anaya.Integration.Application.Commands.IntegrationConfigs;
using Anaya.Integration.Application.Queries.IntegrationConfigs;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Integration.Api.Controllers;

/// <summary>
/// Configuration for a registered external system. Reads need
/// integration.read, writes need integration.write. Secrets are stored
/// as secret references only, never as raw secret values — the config
/// value is the caller's reference, and this service never resolves it.
/// </summary>
[Route("api/integration-configs")]
public sealed class IntegrationConfigsController : ApiControllerBase
{
    private readonly ISender _sender;

    public IntegrationConfigsController(ISender sender)
    {
        _sender = sender;
    }

    [HttpGet]
    [RequirePermission("integration.read")]
    public async Task<ActionResult<PagedResult<IntegrationConfigResponse>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        [FromQuery] Guid? externalSystemId = null, [FromQuery] string? configKey = null,
        CancellationToken ct = default)
    {
        var result = await _sender.Send(
            new ListIntegrationConfigsQuery(new PaginationParams(page, pageSize),
                externalSystemId, configKey), ct);
        return ToActionResult(result);
    }

    [HttpGet("{id:guid}")]
    [RequirePermission("integration.read")]
    public async Task<ActionResult<IntegrationConfigResponse>> Get(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new GetIntegrationConfigByIdQuery(id), ct);
        return ToActionResult(result);
    }

    [HttpPost]
    [RequirePermission("integration.write")]
    public async Task<ActionResult<IntegrationConfigResponse>> Create(
        [FromBody] CreateIntegrationConfigRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new CreateIntegrationConfigCommand(request), ct);
        if (result.IsFailure)
        {
            return ToActionResult(result);
        }

        return CreatedAtAction(nameof(Get), new { id = result.Value!.Id }, result.Value);
    }

    [HttpPut("{id:guid}")]
    [RequirePermission("integration.write")]
    public async Task<ActionResult<IntegrationConfigResponse>> Update(Guid id,
        [FromBody] UpdateIntegrationConfigRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new UpdateIntegrationConfigCommand(id, request), ct);
        return ToActionResult(result);
    }

    [HttpDelete("{id:guid}")]
    [RequirePermission("integration.write")]
    public async Task<ActionResult> Delete(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new DeleteIntegrationConfigCommand(id), ct);
        return ToActionResult(result);
    }
}
