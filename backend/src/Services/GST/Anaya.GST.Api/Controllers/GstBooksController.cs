using Anaya.GST.Application.Books;
using Anaya.Shared.Security;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.GST.Api.Controllers;

/// <summary>
/// Slice 12 GST books (S-E10.6–S-E10.9, S-E11.10 backend): registration
/// masters, GST summary + HSN summary + invoice register from the
/// auto-posted ledger, GSTR-1/3B generation/validation/JSON export/ARN,
/// GSTR-2B import + ITC matching workbench, ITC reversal/eligibility, and
/// the e-invoice/e-way placeholder queue (NOT_CONFIGURED provider).
/// Reads gst.read; writes gst.write; filing gst.file; ITC gst.itc.manage.
/// </summary>
[Route("api/gst-books")]
public sealed class GstBooksController : ApiControllerBase
{
    private readonly GstBooksService _books;

    public GstBooksController(GstBooksService books) => _books = books;

    private static string CurrentPeriod() =>
        $"{DateTime.UtcNow.Year:D4}-{DateTime.UtcNow.Month:D2}";

    [HttpGet("registrations")]
    [RequirePermission("gst.read")]
    public async Task<ActionResult<IReadOnlyList<RegistrationResponse>>> Registrations(
        CancellationToken ct) => Ok(await _books.ListRegistrationsAsync(ct));

    [HttpPost("registrations")]
    [RequirePermission("gst.write")]
    public async Task<ActionResult<RegistrationResponse>> CreateRegistration(
        [FromBody] RegistrationRequest request, CancellationToken ct) =>
        ToActionResult(await _books.CreateRegistrationAsync(request, ct));

    [HttpGet("summary")]
    [RequirePermission("gst.read")]
    public async Task<ActionResult<GstSummaryResponse>> Summary(
        [FromQuery] string? period, CancellationToken ct) =>
        Ok(await _books.SummaryAsync(period ?? CurrentPeriod(), ct));

    [HttpGet("hsn-summary")]
    [RequirePermission("gst.read")]
    public async Task<ActionResult<IReadOnlyList<HsnSummaryRow>>> HsnSummary(
        [FromQuery] string? period, CancellationToken ct) =>
        Ok(await _books.HsnSummaryAsync(period ?? CurrentPeriod(), ct));

    [HttpGet("invoice-register")]
    [RequirePermission("gst.read")]
    public async Task<ActionResult<IReadOnlyList<object>>> InvoiceRegister(
        [FromQuery] string? period, CancellationToken ct) =>
        Ok(await _books.InvoiceRegisterAsync(period ?? CurrentPeriod(), ct));

    [HttpGet("filings")]
    [RequirePermission("gst.read")]
    public async Task<ActionResult<IReadOnlyList<FilingResponse>>> Filings(
        CancellationToken ct) => Ok(await _books.ListFilingsAsync(ct));

    [HttpPost("filings/generate")]
    [RequirePermission("gst.write")]
    public async Task<ActionResult<FilingResponse>> Generate(
        [FromBody] GenerateReturnRequest request, CancellationToken ct) =>
        ToActionResult(await _books.GenerateReturnAsync(request, ct));

    /// <summary>JSON export of the generated return (portal upload is a
    /// placeholder; this file is what the CA/portal flow consumes).</summary>
    [HttpGet("filings/{id:guid}/export")]
    [RequirePermission("gst.read")]
    public async Task<IActionResult> ExportFiling(Guid id, CancellationToken ct)
    {
        var filings = await _books.ListFilingsAsync(ct);
        var filing = filings.FirstOrDefault(f => f.Id == id);
        if (filing is null) return NotFound();
        return Content(filing.Summary?.GetRawText() ?? "{}",
            "application/json");
    }

    [HttpPost("filings/{id:guid}/file")]
    [RequirePermission("gst.file")]
    public async Task<ActionResult<FilingResponse>> File(Guid id,
        [FromBody] Dictionary<string, string?>? body, CancellationToken ct) =>
        ToActionResult(await _books.FileReturnAsync(id,
            body is not null && body.TryGetValue("arn", out var arn) ? arn : null, ct));

    [HttpPost("gstr2b/import")]
    [RequirePermission("gst.itc.manage")]
    public async Task<ActionResult<Gstr2bImportResult>> Import2b(
        [FromBody] Gstr2bImportRequest request, CancellationToken ct) =>
        Ok(await _books.Import2bAsync(request, ct));

    [HttpPost("itc/match")]
    [RequirePermission("gst.itc.manage")]
    public async Task<ActionResult<ItcMatchResult>> MatchItc(
        [FromQuery] string? period, CancellationToken ct) =>
        Ok(await _books.MatchItcAsync(period ?? CurrentPeriod(), ct));

    [HttpGet("itc/claims")]
    [RequirePermission("gst.read")]
    public async Task<ActionResult<IReadOnlyList<ItcClaimDetailResponse>>> ItcClaims(
        [FromQuery] string? period, CancellationToken ct) =>
        Ok(await _books.ListItcClaimsAsync(period, ct));

    [HttpGet("itc/reversal-due")]
    [RequirePermission("gst.read")]
    public async Task<ActionResult<IReadOnlyList<ItcClaimDetailResponse>>> ReversalDue(
        CancellationToken ct) =>
        Ok(await _books.ItcReversalDueAsync(DateOnly.FromDateTime(DateTime.UtcNow), ct));

    [HttpPost("itc/claims/{id:guid}/reverse")]
    [RequirePermission("gst.itc.manage")]
    public async Task<ActionResult<ItcClaimDetailResponse>> ReverseItc(Guid id,
        [FromBody] ReverseItcRequest request, CancellationToken ct) =>
        ToActionResult(await _books.ReverseItcAsync(id, request, ct));

    [HttpPost("itc/claims/{id:guid}/eligibility")]
    [RequirePermission("gst.itc.manage")]
    public async Task<ActionResult<ItcClaimDetailResponse>> Eligibility(Guid id,
        [FromBody] EligibilityRequest request, CancellationToken ct) =>
        ToActionResult(await _books.SetEligibilityAsync(id, request, ct));

    [HttpGet("itc/mismatch-cases")]
    [RequirePermission("gst.read")]
    public async Task<ActionResult<IReadOnlyList<MismatchCaseResponse>>> MismatchCases(
        [FromQuery] string? status, CancellationToken ct) =>
        Ok(await _books.ListMismatchCasesAsync(status, ct));

    [HttpPost("itc/mismatch-cases/{id:guid}/resolve")]
    [RequirePermission("gst.itc.manage")]
    public async Task<ActionResult> ResolveCase(Guid id,
        [FromBody] ResolveCaseRequest request, CancellationToken ct)
    {
        var actor = CurrentUserId();
        if (actor.IsFailure) return ToActionResult(actor);
        return ToActionResult(await _books.ResolveMismatchCaseAsync(id, request,
            actor.Value, ct));
    }

    [HttpGet("e-invoices")]
    [RequirePermission("gst.read")]
    public async Task<ActionResult<IReadOnlyList<EDocumentResponse>>> EInvoices(
        CancellationToken ct) => Ok(await _books.ListEInvoicesAsync(ct));

    [HttpPost("e-invoices/request")]
    [RequirePermission("gst.write")]
    public async Task<ActionResult<EDocumentResponse>> RequestEInvoice(
        [FromBody] EDocumentRequest request, CancellationToken ct) =>
        ToActionResult(await _books.RequestEInvoiceAsync(request, ct));

    [HttpPost("e-invoices/{id:guid}/retry")]
    [RequirePermission("gst.write")]
    public async Task<ActionResult<EDocumentResponse>> RetryEInvoice(Guid id,
        CancellationToken ct) => ToActionResult(await _books.RetryEInvoiceAsync(id, ct));

    [HttpPost("e-invoices/{id:guid}/cancel")]
    [RequirePermission("gst.write")]
    public async Task<ActionResult<EDocumentResponse>> CancelEInvoice(Guid id,
        CancellationToken ct) => ToActionResult(await _books.CancelEInvoiceAsync(id, ct));

    [HttpGet("e-way-bills")]
    [RequirePermission("gst.read")]
    public async Task<ActionResult<IReadOnlyList<EDocumentResponse>>> EWayBills(
        CancellationToken ct) => Ok(await _books.ListEWayBillsAsync(ct));

    [HttpPost("e-way-bills/request")]
    [RequirePermission("gst.write")]
    public async Task<ActionResult<EDocumentResponse>> RequestEWayBill(
        [FromBody] EDocumentRequest request, CancellationToken ct) =>
        ToActionResult(await _books.RequestEWayBillAsync(request, ct));
}
