using Anaya.Procurement.Application;
using Anaya.Procurement.Application.Terms;
using Anaya.Shared.Security;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Procurement.Api.Controllers;

/// <summary>
/// Slice 12 supplier terms (S-E10.14): lead time/MOQ/rating/payment terms,
/// price terms (price lists), PO price suggestion, and the configurable
/// 3-way match tolerance. Supplier portal/EDI remains a placeholder
/// contract — no vendor named.
/// </summary>
[Route("api/supplier-terms")]
public sealed class SupplierTermsController : ApiControllerBase
{
    private readonly SupplierTermsService _terms;

    public SupplierTermsController(SupplierTermsService terms) => _terms = terms;

    [HttpPut("suppliers/{supplierId:guid}")]
    [RequirePermission("procurement.write")]
    public async Task<ActionResult<SupplierResponse>> SetTerms(Guid supplierId,
        [FromBody] SupplierTermsRequest request, CancellationToken ct) =>
        ToActionResult(await _terms.SetTermsAsync(supplierId, request, ct));

    [HttpGet("price-terms")]
    [RequirePermission("procurement.read")]
    public async Task<ActionResult<IReadOnlyList<PriceTermResponse>>> PriceTerms(
        [FromQuery] Guid? supplierId, [FromQuery] Guid? skuId, CancellationToken ct) =>
        Ok(await _terms.ListPriceTermsAsync(supplierId, skuId, ct));

    [HttpPost("price-terms")]
    [RequirePermission("procurement.write")]
    public async Task<ActionResult<PriceTermResponse>> CreatePriceTerm(
        [FromBody] PriceTermRequest request, CancellationToken ct) =>
        ToActionResult(await _terms.CreatePriceTermAsync(request, ct));

    [HttpGet("suggestion")]
    [RequirePermission("procurement.read")]
    public async Task<ActionResult<PriceSuggestionResponse>> Suggestion(
        [FromQuery] Guid supplierId, [FromQuery] Guid skuId, CancellationToken ct) =>
        Ok(await _terms.SuggestAsync(supplierId, skuId, ct));

    [HttpGet("match-tolerance")]
    [RequirePermission("procurement.read")]
    public async Task<ActionResult<ToleranceResponse>> Tolerance(CancellationToken ct) =>
        Ok(await _terms.GetToleranceAsync(ct));

    [HttpPut("match-tolerance")]
    [RequirePermission("procurement.write")]
    public async Task<ActionResult<ToleranceResponse>> SetTolerance(
        [FromBody] ToleranceRequest request, CancellationToken ct) =>
        ToActionResult(await _terms.SetToleranceAsync(request, ct));
}
