using Anaya.Orders.Application;
using Anaya.Orders.Application.Commands.Channels;
using Anaya.Orders.Application.Queries.Channels;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Orders.Api.Controllers;

/// <summary>
/// Channels: the sales channels an order can come through (retail, wholesale,
/// online, marketplaces). Reads need orders.read, writes need orders.write.
/// Code is globally unique per the DDL — a duplicate returns 409. Creating a
/// channel emits ChannelCreated.
/// </summary>
[Route("api/channels")]
public sealed class ChannelsController : ApiControllerBase
{
    private readonly ISender _sender;

    public ChannelsController(ISender sender)
    {
        _sender = sender;
    }

    [HttpGet]
    [RequirePermission("orders.read")]
    public async Task<ActionResult<PagedResult<ChannelResponse>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        CancellationToken ct = default)
    {
        var result = await _sender.Send(
            new ListChannelsQuery(new PaginationParams(page, pageSize)), ct);
        return ToActionResult(result);
    }

    [HttpGet("{id:guid}")]
    [RequirePermission("orders.read")]
    public async Task<ActionResult<ChannelResponse>> Get(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new GetChannelByIdQuery(id), ct);
        return ToActionResult(result);
    }

    [HttpPost]
    [RequirePermission("orders.write")]
    public async Task<ActionResult<ChannelResponse>> Create(
        [FromBody] CreateChannelRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new CreateChannelCommand(request), ct);
        if (result.IsFailure)
        {
            return ToActionResult(result);
        }

        return CreatedAtAction(nameof(Get), new { id = result.Value!.Id }, result.Value);
    }

    [HttpPut("{id:guid}")]
    [RequirePermission("orders.write")]
    public async Task<ActionResult<ChannelResponse>> Update(Guid id,
        [FromBody] UpdateChannelRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new UpdateChannelCommand(id, request), ct);
        return ToActionResult(result);
    }

    [HttpDelete("{id:guid}")]
    [RequirePermission("orders.write")]
    public async Task<ActionResult> Delete(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new DeleteChannelCommand(id), ct);
        return ToActionResult(result);
    }
}
