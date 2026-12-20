using Anaya.Catalog.Application;
using Anaya.Catalog.Application.Commands.Skus;
using Anaya.Catalog.Application.Queries.Skus;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Catalog.Api.Controllers;

/// <summary>
/// SKUs. Reads need catalog.read, writes need catalog.write. The SKU read-through
/// cache lives in the query handlers, not here — controllers stay thin.
/// </summary>
[Route("api/skus")]
public sealed class SkusController : ApiControllerBase
{
    private readonly ISender _sender;

    public SkusController(ISender sender)
    {
        _sender = sender;
    }

    [HttpGet]
    [RequirePermission("catalog.read")]
    public async Task<ActionResult<PagedResult<SkuResponse>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        [FromQuery] Guid? categoryId = null, [FromQuery] string? search = null,
        CancellationToken ct = default)
    {
        var result = await _sender.Send(
            new ListSkusQuery(new PaginationParams(page, pageSize), categoryId, search), ct);
        return ToActionResult(result);
    }

    /// <summary>Exact barcode/PLU/embedded-weight lookup (S-E2.13) —
    /// indexed, resolves beyond the first page; 404 carries the manager flow.</summary>
    [HttpGet("lookup")]
    [RequirePermission("catalog.read")]
    public async Task<ActionResult<BarcodeLookupResponse>> Lookup(
        [FromQuery] string code, CancellationToken ct)
    {
        var result = await _sender.Send(new LookupBarcodeQuery(code), ct);
        return ToActionResult(result);
    }

    [HttpGet("{id:guid}")]
    [RequirePermission("catalog.read")]
    public async Task<ActionResult<SkuResponse>> Get(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new GetSkuByIdQuery(id), ct);
        return ToActionResult(result);
    }

    [HttpPost]
    [RequirePermission("catalog.write")]
    public async Task<ActionResult<SkuResponse>> Create([FromBody] CreateSkuRequest request,
        CancellationToken ct)
    {
        var result = await _sender.Send(new CreateSkuCommand(request), ct);
        if (result.IsFailure)
        {
            return ToActionResult(result);
        }

        return CreatedAtAction(nameof(Get), new { id = result.Value!.Id }, result.Value);
    }

    [HttpPut("{id:guid}")]
    [RequirePermission("catalog.write")]
    public async Task<ActionResult<SkuResponse>> Update(Guid id, [FromBody] UpdateSkuRequest request,
        CancellationToken ct)
    {
        var result = await _sender.Send(new UpdateSkuCommand(id, request), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/deactivate")]
    [RequirePermission("catalog.write")]
    public async Task<ActionResult<SkuResponse>> Deactivate(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new DeactivateSkuCommand(id), ct);
        return ToActionResult(result);
    }

    [HttpGet("{id:guid}/uoms")]
    [RequirePermission("catalog.read")]
    public async Task<ActionResult<PagedResult<SkuUomConversionResponse>>> ListUomConversions(Guid id,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken ct = default)
    {
        var result = await _sender.Send(
            new ListSkuUomConversionsQuery(id, new PaginationParams(page, pageSize)), ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/uoms")]
    [RequirePermission("catalog.write")]
    public async Task<ActionResult<SkuUomConversionResponse>> AddUomConversion(Guid id,
        [FromBody] CreateSkuUomConversionRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new AddSkuUomConversionCommand(id, request), ct);
        if (result.IsFailure)
        {
            return ToActionResult(result);
        }

        return CreatedAtAction(nameof(ListUomConversions), new { id }, result.Value);
    }

    /// <summary>Barcode register for one SKU (S-E6.2): primary/pack/alias.</summary>
    [HttpGet("{id:guid}/barcodes")]
    [RequirePermission("catalog.read")]
    public async Task<ActionResult<PagedResult<SkuBarcodeResponse>>> ListBarcodes(
        Guid id, [FromQuery] int page = 1, [FromQuery] int pageSize = 50,
        CancellationToken ct = default) =>
        ToActionResult(await _sender.Send(
            new ListSkuBarcodesQuery(id, new PaginationParams(page, pageSize)), ct));

    [HttpPost("{id:guid}/barcodes")]
    [RequirePermission("catalog.write")]
    public async Task<ActionResult<SkuBarcodeResponse>> AddBarcode(Guid id,
        [FromBody] CreateSkuBarcodeRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new AddSkuBarcodeCommand(id, request), ct);
        return result.IsFailure
            ? ToActionResult(result)
            : CreatedAtAction(nameof(ListBarcodes), new { id }, result.Value);
    }

    [HttpPost("barcodes/{barcodeId:guid}/deactivate")]
    [RequirePermission("catalog.write")]
    public async Task<ActionResult<SkuBarcodeResponse>> DeactivateBarcode(
        Guid barcodeId, CancellationToken ct) =>
        ToActionResult(await _sender.Send(
            new DeactivateSkuBarcodeCommand(barcodeId), ct));
}
