using Anaya.Orders.Application;
using Anaya.Orders.Application.Commands.CreditChecks;
using Anaya.Orders.Application.Queries.CreditChecks;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Orders.Api.Controllers;

/// <summary>
/// Credit checks: the B2B credit gate (ATP-13) runs before any stock is
/// reserved for a wholesale order. Reads need orders.read, writes need
/// orders.write. A BLOCKED result holds the order. Running a check emits
/// OrderCreditChecked.
/// </summary>
[Route("api/credit-checks")]
public sealed class CreditChecksController : ApiControllerBase
{
    private readonly ISender _sender;

    public CreditChecksController(ISender sender)
    {
        _sender = sender;
    }

    [HttpGet]
    [RequirePermission("orders.read")]
    public async Task<ActionResult<PagedResult<CreditCheckResponse>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        [FromQuery] Guid? b2bCustomerId = null, [FromQuery] Guid? orderId = null,
        [FromQuery(Name = "result")] string? resultFilter = null, CancellationToken ct = default)
    {
        var result = await _sender.Send(
            new ListCreditChecksQuery(new PaginationParams(page, pageSize),
                b2bCustomerId, orderId, resultFilter), ct);
        return ToActionResult(result);
    }

    [HttpGet("{id:guid}")]
    [RequirePermission("orders.read")]
    public async Task<ActionResult<CreditCheckResponse>> Get(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new GetCreditCheckByIdQuery(id), ct);
        return ToActionResult(result);
    }

    [HttpPost]
    [RequirePermission("orders.write")]
    public async Task<ActionResult<CreditCheckResponse>> Run(
        [FromBody] RunCreditCheckRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new RunCreditCheckCommand(request), ct);
        if (result.IsFailure)
        {
            return ToActionResult(result);
        }

        return CreatedAtAction(nameof(Get), new { id = result.Value!.Id }, result.Value);
    }
}
