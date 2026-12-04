using Anaya.Integration.Application;
using Anaya.Integration.Application.Commands.WebhookDeliveries;
using Anaya.Integration.Application.Queries.WebhookDeliveries;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Integration.Api.Controllers;

/// <summary>
/// Delivery attempts for a webhook. Reads need integration.read, writes
/// need integration.write. Deliveries are RECORDED through this API by
/// whatever runs the dispatch (a future worker); the outcome is reported
/// via mark-delivered / mark-failed. Recording a delivery does not send
/// anything — no live HTTP call is made from this service.
/// </summary>
[Route("api/webhook-deliveries")]
public sealed class WebhookDeliveriesController : ApiControllerBase
{
    private readonly ISender _sender;

    public WebhookDeliveriesController(ISender sender)
    {
        _sender = sender;
    }

    [HttpGet]
    [RequirePermission("integration.read")]
    public async Task<ActionResult<PagedResult<WebhookDeliveryResponse>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        [FromQuery] Guid? webhookId = null, [FromQuery] string? status = null,
        CancellationToken ct = default)
    {
        var result = await _sender.Send(
            new ListWebhookDeliveriesQuery(new PaginationParams(page, pageSize),
                webhookId, status), ct);
        return ToActionResult(result);
    }

    [HttpGet("{id:guid}")]
    [RequirePermission("integration.read")]
    public async Task<ActionResult<WebhookDeliveryResponse>> Get(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new GetWebhookDeliveryByIdQuery(id), ct);
        return ToActionResult(result);
    }

    [HttpPost]
    [RequirePermission("integration.write")]
    public async Task<ActionResult<WebhookDeliveryResponse>> Record(
        [FromBody] RecordWebhookDeliveryRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new RecordWebhookDeliveryCommand(request), ct);
        if (result.IsFailure)
        {
            return ToActionResult(result);
        }

        return CreatedAtAction(nameof(Get), new { id = result.Value!.Id }, result.Value);
    }

    [HttpPost("{id:guid}/mark-delivered")]
    [RequirePermission("integration.write")]
    public async Task<ActionResult<WebhookDeliveryResponse>> MarkDelivered(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new MarkWebhookDeliveryDeliveredCommand(id), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/mark-failed")]
    [RequirePermission("integration.write")]
    public async Task<ActionResult<WebhookDeliveryResponse>> MarkFailed(Guid id,
        [FromBody] MarkWebhookDeliveryFailedRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new MarkWebhookDeliveryFailedCommand(id, request), ct);
        return ToActionResult(result);
    }
}
