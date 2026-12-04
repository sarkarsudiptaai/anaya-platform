using Anaya.Integration.Application;
using Anaya.Integration.Application.Commands.Webhooks;
using Anaya.Integration.Application.Queries.Webhooks;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Integration.Api.Controllers;

/// <summary>
/// Outbound webhook subscriptions per external system. Reads need
/// integration.read, writes need integration.write. A subscription is a
/// record of intent: no live HTTP call is made from this service — the
/// dispatch itself is the swappable IWebhookDispatcher, log-only by
/// default (Babi's placeholder decision).
/// </summary>
[Route("api/webhooks")]
public sealed class WebhooksController : ApiControllerBase
{
    private readonly ISender _sender;

    public WebhooksController(ISender sender)
    {
        _sender = sender;
    }

    [HttpGet]
    [RequirePermission("integration.read")]
    public async Task<ActionResult<PagedResult<WebhookResponse>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        [FromQuery] Guid? externalSystemId = null, [FromQuery] string? eventType = null,
        [FromQuery] string? status = null, CancellationToken ct = default)
    {
        var result = await _sender.Send(
            new ListWebhooksQuery(new PaginationParams(page, pageSize),
                externalSystemId, eventType, status), ct);
        return ToActionResult(result);
    }

    [HttpGet("{id:guid}")]
    [RequirePermission("integration.read")]
    public async Task<ActionResult<WebhookResponse>> Get(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new GetWebhookByIdQuery(id), ct);
        return ToActionResult(result);
    }

    [HttpPost]
    [RequirePermission("integration.write")]
    public async Task<ActionResult<WebhookResponse>> Create(
        [FromBody] CreateWebhookRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new CreateWebhookCommand(request), ct);
        if (result.IsFailure)
        {
            return ToActionResult(result);
        }

        return CreatedAtAction(nameof(Get), new { id = result.Value!.Id }, result.Value);
    }

    [HttpPut("{id:guid}")]
    [RequirePermission("integration.write")]
    public async Task<ActionResult<WebhookResponse>> Update(Guid id,
        [FromBody] UpdateWebhookRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new UpdateWebhookCommand(id, request), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/activate")]
    [RequirePermission("integration.write")]
    public async Task<ActionResult<WebhookResponse>> Activate(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new ActivateWebhookCommand(id), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/deactivate")]
    [RequirePermission("integration.write")]
    public async Task<ActionResult<WebhookResponse>> Deactivate(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new DeactivateWebhookCommand(id), ct);
        return ToActionResult(result);
    }

    [HttpDelete("{id:guid}")]
    [RequirePermission("integration.write")]
    public async Task<ActionResult> Delete(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new DeleteWebhookCommand(id), ct);
        return ToActionResult(result);
    }
}
