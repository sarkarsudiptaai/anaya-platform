using Anaya.Reporting.Application;
using Anaya.Reporting.Application.Queries.KpiValues;
using Anaya.Reporting.Domain;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Reporting.Api.Controllers;

/// <summary>
/// Computed KPI values (collection kpi_values): one document per
/// (kpiId, tenant, period, dimensions). Values are written by the
/// consumers, never typed through this API — there is no create here.
/// Reads need reporting.read. The single-value read takes the dimension
/// cut as query parameters; a value row with no dimensions is the
/// tenant-wide figure for that period.
/// </summary>
[Route("api/kpi-values")]
public sealed class KpiValuesController : ApiControllerBase
{
    private readonly ISender _sender;

    public KpiValuesController(ISender sender)
    {
        _sender = sender;
    }

    [HttpGet]
    [RequirePermission("reporting.read")]
    public async Task<ActionResult<PagedResult<KpiValueResponse>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        [FromQuery] string? kpiId = null, [FromQuery] string? period = null,
        CancellationToken ct = default)
    {
        var result = await _sender.Send(
            new ListKpiValuesQuery(new PaginationParams(page, pageSize), kpiId, period), ct);
        return ToActionResult(result);
    }

    [HttpGet("{kpiId}/{period}")]
    [RequirePermission("reporting.read")]
    public async Task<ActionResult<KpiValueResponse>> Get(string kpiId, string period,
        [FromQuery] Guid? storeId = null, [FromQuery] Guid? categoryId = null,
        [FromQuery] Guid? skuId = null, [FromQuery] Guid? cashierId = null,
        [FromQuery] Guid? supplierId = null, [FromQuery] string? channel = null,
        CancellationToken ct = default)
    {
        var dimensions = new KpiDimensions(storeId, categoryId, skuId, cashierId, supplierId, channel);
        var result = await _sender.Send(new GetKpiValueQuery(kpiId, period, dimensions), ct);
        return ToActionResult(result);
    }
}
