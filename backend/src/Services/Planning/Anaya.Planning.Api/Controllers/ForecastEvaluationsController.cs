using Anaya.Planning.Application;
using Anaya.Planning.Application.Commands.ForecastEvaluations;
using Anaya.Planning.Application.Queries.ForecastEvaluations;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Planning.Api.Controllers;

/// <summary>
/// Forecast accuracy per K47: WAPE and Bias, never MAPE alone. Reads need
/// planning.read, writes need planning.write. An evaluation records the
/// measures as given — the aggregate sums live outside the row, so no
/// computation is invented here. Evaluations are append-only: create and
/// read, never edited or deleted.
/// </summary>
[Route("api/forecast-evaluations")]
public sealed class ForecastEvaluationsController : ApiControllerBase
{
    private readonly ISender _sender;

    public ForecastEvaluationsController(ISender sender)
    {
        _sender = sender;
    }

    [HttpGet]
    [RequirePermission("planning.read")]
    public async Task<ActionResult<PagedResult<ForecastEvaluationResponse>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        [FromQuery] Guid? forecastId = null, CancellationToken ct = default)
    {
        var result = await _sender.Send(
            new ListForecastEvaluationsQuery(new PaginationParams(page, pageSize), forecastId), ct);
        return ToActionResult(result);
    }

    [HttpGet("{id:guid}")]
    [RequirePermission("planning.read")]
    public async Task<ActionResult<ForecastEvaluationResponse>> Get(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new GetForecastEvaluationByIdQuery(id), ct);
        return ToActionResult(result);
    }

    [HttpPost]
    [RequirePermission("planning.write")]
    public async Task<ActionResult<ForecastEvaluationResponse>> Create(
        [FromBody] CreateForecastEvaluationRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new CreateForecastEvaluationCommand(request), ct);
        if (result.IsFailure)
        {
            return ToActionResult(result);
        }

        return CreatedAtAction(nameof(Get), new { id = result.Value!.Id }, result.Value);
    }
}
