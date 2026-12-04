using Anaya.Reporting.Application;
using Anaya.Reporting.Application.Queries.Definitions;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Reporting.Api.Controllers;

/// <summary>
/// The D8 KPI catalog as data (52 KPIs K01–K52, seeded per tenant).
/// Read-only at runtime — definitions are never created, updated or
/// deleted through the API. Reads need reporting.read.
/// </summary>
[Route("api/kpi-definitions")]
public sealed class KpiDefinitionsController : ApiControllerBase
{
    private readonly ISender _sender;

    public KpiDefinitionsController(ISender sender)
    {
        _sender = sender;
    }

    [HttpGet]
    [RequirePermission("reporting.read")]
    public async Task<ActionResult<PagedResult<KpiDefinitionResponse>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        [FromQuery] string? domain = null,
        CancellationToken ct = default)
    {
        var result = await _sender.Send(
            new ListKpiDefinitionsQuery(new PaginationParams(page, pageSize), domain), ct);
        return ToActionResult(result);
    }

    [HttpGet("{kpiId}")]
    [RequirePermission("reporting.read")]
    public async Task<ActionResult<KpiDefinitionResponse>> Get(string kpiId, CancellationToken ct)
    {
        var result = await _sender.Send(new GetKpiDefinitionQuery(kpiId), ct);
        return ToActionResult(result);
    }
}
