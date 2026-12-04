using Anaya.Planning.Application;
using Anaya.Planning.Application.Commands.Forecasts;
using Anaya.Planning.Application.Queries.Forecasts;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Planning.Api.Controllers;

/// <summary>
/// Forecast and actual quantity per SKU, store and period. Reads need
/// planning.read, writes need planning.write. No forecasting model is
/// invented: a forecast is a quantity the caller states, and the actual is
/// recorded as the period's sales become known (RecordActualQty). One
/// forecast per (SKU, store, period) per tenant.
/// </summary>
[Route("api/forecasts")]
public sealed class ForecastsController : ApiControllerBase
{
    private readonly ISender _sender;

    public ForecastsController(ISender sender)
    {
        _sender = sender;
    }

    [HttpGet]
    [RequirePermission("planning.read")]
    public async Task<ActionResult<PagedResult<ForecastResponse>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        [FromQuery] Guid? skuId = null, [FromQuery] Guid? storeId = null,
        [FromQuery] string? period = null, CancellationToken ct = default)
    {
        var result = await _sender.Send(
            new ListForecastsQuery(new PaginationParams(page, pageSize), skuId, storeId, period), ct);
        return ToActionResult(result);
    }

    [HttpGet("{id:guid}")]
    [RequirePermission("planning.read")]
    public async Task<ActionResult<ForecastResponse>> Get(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new GetForecastByIdQuery(id), ct);
        return ToActionResult(result);
    }

    [HttpPost]
    [RequirePermission("planning.write")]
    public async Task<ActionResult<ForecastResponse>> Create(
        [FromBody] CreateForecastRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new CreateForecastCommand(request), ct);
        if (result.IsFailure)
        {
            return ToActionResult(result);
        }

        return CreatedAtAction(nameof(Get), new { id = result.Value!.Id }, result.Value);
    }

    [HttpPut("{id:guid}")]
    [RequirePermission("planning.write")]
    public async Task<ActionResult<ForecastResponse>> Update(Guid id,
        [FromBody] UpdateForecastRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new UpdateForecastCommand(id, request), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/record-actual")]
    [RequirePermission("planning.write")]
    public async Task<ActionResult<ForecastResponse>> RecordActual(Guid id,
        [FromBody] RecordActualQtyRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new RecordActualQtyCommand(id, request), ct);
        return ToActionResult(result);
    }

    [HttpDelete("{id:guid}")]
    [RequirePermission("planning.write")]
    public async Task<ActionResult> Delete(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new DeleteForecastCommand(id), ct);
        return ToActionResult(result);
    }
}
