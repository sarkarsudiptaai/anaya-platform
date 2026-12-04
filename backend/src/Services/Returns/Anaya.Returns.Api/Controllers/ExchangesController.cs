using Anaya.Returns.Application;
using Anaya.Returns.Application.Commands.Exchanges;
using Anaya.Returns.Application.Queries.Exchanges;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Returns.Api.Controllers;

/// <summary>
/// Exchanges: replacement item given for a returned item, with any price
/// difference owed by either side. The difference is positive when the
/// customer pays extra and negative when the customer is owed money — the
/// sign is the direction, not an error. Creating an exchange is what marks
/// the return EXCHANGED. Exchanges are audit records — never updated or
/// deleted. Reads need returns.read, writes need returns.write.
/// </summary>
[Route("api/returns/{returnId:guid}/exchanges")]
public sealed class ExchangesController : ApiControllerBase
{
    private readonly ISender _sender;

    public ExchangesController(ISender sender)
    {
        _sender = sender;
    }

    [HttpGet]
    [RequirePermission("returns.read")]
    public async Task<ActionResult<PagedResult<ExchangeResponse>>> List(Guid returnId,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        CancellationToken ct = default)
    {
        var result = await _sender.Send(
            new ListExchangesQuery(returnId, new PaginationParams(page, pageSize)), ct);
        return ToActionResult(result);
    }

    [HttpGet("{id:guid}")]
    [RequirePermission("returns.read")]
    public async Task<ActionResult<ExchangeResponse>> Get(Guid returnId, Guid id,
        CancellationToken ct)
    {
        var result = await _sender.Send(new GetExchangeByIdQuery(id), ct);
        return ToActionResult(result);
    }

    [HttpPost]
    [RequirePermission("returns.write")]
    public async Task<ActionResult<ExchangeResponse>> Create(Guid returnId,
        [FromBody] CreateExchangeRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new CreateExchangeCommand(returnId, request), ct);
        if (result.IsFailure)
        {
            return ToActionResult(result);
        }

        return CreatedAtAction(nameof(Get), new { returnId, id = result.Value!.Id }, result.Value);
    }
}
