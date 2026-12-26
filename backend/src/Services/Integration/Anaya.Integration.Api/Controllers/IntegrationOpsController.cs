using Anaya.Integration.Application.Services;
using Anaya.Shared.Security;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Integration.Api.Controllers;

/// <summary>
/// Slice 14 (E15) operations surface: adapter catalogue + typed adapter
/// calls (NOT_CONFIGURED until a vendor freeze — no live vendor call),
/// signed dispatch run, DLQ/failure replay, event routing test,
/// import/export pipeline, health. Reads integration.read; dispatch/
/// replay integration.dispatch; import/export integration.importexport.
/// </summary>
[Route("api/ops")]
public sealed class IntegrationOpsController : ApiControllerBase
{
    private readonly IntegrationOpsService _ops;
    private readonly IPaymentGatewayAdapter _payment;
    private readonly IMarketplaceAdapter _marketplace;
    private readonly ILogisticsAdapter _logistics;
    private readonly IEInvoiceAdapter _einvoice;
    private readonly IBankAdapter _bank;
    private readonly ISsoAdapter _sso;

    public IntegrationOpsController(IntegrationOpsService ops,
        IPaymentGatewayAdapter payment, IMarketplaceAdapter marketplace,
        ILogisticsAdapter logistics, IEInvoiceAdapter einvoice,
        IBankAdapter bank, ISsoAdapter sso)
    {
        _ops = ops; _payment = payment; _marketplace = marketplace;
        _logistics = logistics; _einvoice = einvoice; _bank = bank; _sso = sso;
    }

    [HttpGet("adapters")]
    [RequirePermission("integration.read")]
    public IActionResult Adapters() => Ok(new
    {
        points = AdapterCatalog.Points,
        note = "All 7 points are interface+config placeholders. No vendor " +
               "is named or frozen; calls answer NOT_CONFIGURED. " +
               "E-commerce is a channel adapter (reversible default, " +
               "build-vs-buy not frozen); no storefront is built.",
    });

    [HttpGet("health-summary")]
    [RequirePermission("integration.read")]
    public async Task<IActionResult> HealthSummary(CancellationToken ct)
        => Ok(await _ops.HealthAsync(ct));

    [HttpPost("dispatch/run")]
    [RequirePermission("integration.dispatch")]
    public async Task<IActionResult> DispatchRun(CancellationToken ct)
        => Ok(await _ops.DispatchDueAsync(ct: ct));

    [HttpPost("deliveries/{id:guid}/replay")]
    [RequirePermission("integration.dispatch")]
    public async Task<IActionResult> Replay(Guid id, CancellationToken ct)
    {
        var result = await _ops.ReplayAsync(id, ct);
        return result.IsFailure
            ? ToActionResult(result)
            : Ok(new { id, status = "PENDING", note = "Queued for dispatch." });
    }

    public sealed record RouteEventRequest(string EventType,
        string SourceEventId, string Payload);

    [HttpPost("route-event")]
    [RequirePermission("integration.dispatch")]
    public async Task<IActionResult> RouteEvent(
        [FromBody] RouteEventRequest request, CancellationToken ct)
    {
        // Tenant comes from the JWT via the DbContext filter in ops;
        // route for the caller's tenant only.
        var tenantId = TenantIdFromClaims();
        if (tenantId == Guid.Empty)
            return BadRequest(new { detail = "No tenant claim on token." });
        var created = await _ops.RouteEventAsync(tenantId, request.EventType,
            request.SourceEventId, request.Payload, ct);
        return Ok(new { created });
    }

    private Guid TenantIdFromClaims()
    {
        var raw = User.FindFirst("tenant_id")?.Value
            ?? User.FindFirst("tenantId")?.Value;
        return Guid.TryParse(raw, out var id) ? id : Guid.Empty;
    }

    public sealed record ImportRequest(string EntityType, string Format,
        string Content, Dictionary<string, string>? Mapping,
        string? CommitPolicy, bool DryRun, string? Source);

    [HttpPost("import/run")]
    [RequirePermission("integration.importexport")]
    public async Task<IActionResult> ImportRun(
        [FromBody] ImportRequest request, CancellationToken ct)
    {
        var result = await _ops.RunImportAsync(request.EntityType,
            request.Format, request.Content, request.Mapping,
            request.CommitPolicy ?? "COMMIT_VALID", request.DryRun,
            request.Source ?? "FILE", ct);
        return ToActionResult(result);
    }

    /// <summary>Slice A: apply a prior dry-run import job.</summary>
    [HttpPost("import/{jobId:guid}/apply")]
    [RequirePermission("integration.importexport")]
    public async Task<IActionResult> ImportApply(Guid jobId, CancellationToken ct)
    {
        var result = await _ops.ApplyImportJobAsync(jobId, ct);
        return ToActionResult(result);
    }

    public sealed record ExportRequest(string EntityType, string Format,
        List<Dictionary<string, string>> Rows, string? Schedule);

    [HttpPost("export/run")]
    [RequirePermission("integration.importexport")]
    public async Task<IActionResult> ExportRun(
        [FromBody] ExportRequest request, CancellationToken ct)
    {
        var result = await _ops.RunExportAsync(request.EntityType,
            request.Format, request.Rows, request.Schedule, ct);
        return ToActionResult(result);
    }

    // Typed adapter calls — honest NOT_CONFIGURED until a vendor freeze.
    [HttpPost("adapters/payment/authorize")]
    [RequirePermission("integration.dispatch")]
    public async Task<IActionResult> PaymentAuthorize(
        [FromBody] PaymentAuthorizeRequest request, CancellationToken ct)
        => Ok(await _payment.AuthorizeAsync(request, ct));

    [HttpPost("adapters/marketplace/ingest")]
    [RequirePermission("integration.dispatch")]
    public async Task<IActionResult> MarketplaceIngest(
        [FromBody] Dictionary<string, string> body, CancellationToken ct)
        => Ok(await _marketplace.IngestOrdersAsync(
            body.GetValueOrDefault("channelCode", string.Empty), ct));

    [HttpPost("adapters/logistics/shipment")]
    [RequirePermission("integration.dispatch")]
    public async Task<IActionResult> LogisticsShipment(
        [FromBody] ShipmentRequest request, CancellationToken ct)
        => Ok(await _logistics.CreateShipmentAsync(request, ct));

    [HttpPost("adapters/einvoice/generate")]
    [RequirePermission("integration.dispatch")]
    public async Task<IActionResult> EInvoiceGenerate(
        [FromBody] EInvoiceRequest request, CancellationToken ct)
        => Ok(await _einvoice.GenerateEInvoiceAsync(request, ct));

    [HttpGet("adapters/bank/balance")]
    [RequirePermission("integration.read")]
    public async Task<IActionResult> BankBalance(CancellationToken ct)
        => Ok(await _bank.GetBalanceAsync(ct));

    [HttpGet("adapters/sso/authorize-url")]
    [RequirePermission("integration.read")]
    public async Task<IActionResult> SsoAuthorizeUrl(
        [FromQuery] string redirectUri, [FromQuery] string state,
        CancellationToken ct)
        => Ok(await _sso.AuthorizeUrlAsync(redirectUri, state, ct));
}
