using Anaya.Finance.Application.Books;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Finance.Api.Controllers;

/// <summary>
/// Slice 12 simple traditional books (S-E10.1–S-E10.5, S-E11.3 backend):
/// summary, day book/cash book, sales/purchase/receipts/payments registers,
/// minimal monthly periods, expenses, gift cards, AP/AR ageing + dunning
/// log, maker-checker payment proposals, bank/cash reconciliation queue,
/// failed-posting queue, minimal budget check — plus the accounting
/// import/export integration point (vendor-neutral CSV/JSON, account
/// mappings, import log). Reads finance.read; writes finance.write; period
/// close/lock finance.period.manage; payment approval finance.payment.approve;
/// export finance.export. Legacy finance.write implies the new write codes
/// at enforcement only where the permission handler maps it — re-seed +
/// re-login is the supported path.
/// </summary>
[Route("api/books")]
public sealed class FinanceBooksController : ApiControllerBase
{
    private readonly BooksService _books;

    public FinanceBooksController(BooksService books) => _books = books;

    private static (DateOnly From, DateOnly To) Range(DateOnly? from, DateOnly? to)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        return (from ?? new DateOnly(today.Year, today.Month, 1), to ?? today);
    }

    [HttpGet("summary")]
    [RequirePermission("finance.read")]
    public async Task<ActionResult<BooksSummaryResponse>> Summary(
        [FromQuery] DateOnly? from, [FromQuery] DateOnly? to, CancellationToken ct)
    {
        var (f, t) = Range(from, to);
        return Ok(await _books.SummaryAsync(f, t, ct));
    }

    [HttpGet("day-book")]
    [RequirePermission("finance.read")]
    public async Task<ActionResult<IReadOnlyList<DayBookEntryResponse>>> DayBook(
        [FromQuery] DateOnly? from, [FromQuery] DateOnly? to, CancellationToken ct)
    {
        var (f, t) = Range(from, to);
        return Ok(await _books.DayBookAsync(f, t, null, ct));
    }

    [HttpGet("registers/{kind}")]
    [RequirePermission("finance.read")]
    public async Task<ActionResult<IReadOnlyList<DayBookEntryResponse>>> Register(
        string kind, [FromQuery] DateOnly? from, [FromQuery] DateOnly? to,
        CancellationToken ct)
    {
        var (f, t) = Range(from, to);
        return Ok(await _books.RegisterAsync(kind, f, t, ct));
    }

    [HttpGet("periods")]
    [RequirePermission("finance.read")]
    public async Task<ActionResult<IReadOnlyList<PeriodResponse>>> Periods(CancellationToken ct) =>
        Ok(await _books.ListPeriodsAsync(ct));

    [HttpPost("periods/{period}/{action}")]
    [RequirePermission("finance.period.manage")]
    public async Task<ActionResult<PeriodResponse>> SetPeriod(string period, string action,
        CancellationToken ct)
    {
        var actor = CurrentUserId();
        if (actor.IsFailure) return ToActionResult(actor);
        return ToActionResult(await _books.SetPeriodStatusAsync(period, action, actor.Value, ct));
    }

    [HttpGet("year-end/{year:int}")]
    [RequirePermission("finance.read")]
    public async Task<ActionResult<YearEndSummaryResponse>> YearEnd(int year,
        CancellationToken ct) => Ok(await _books.YearEndAsync(year, ct));

    [HttpGet("expenses")]
    [RequirePermission("finance.read")]
    public async Task<ActionResult<IReadOnlyList<ExpenseResponse>>> Expenses(
        [FromQuery] DateOnly? from, [FromQuery] DateOnly? to, CancellationToken ct)
    {
        var (f, t) = Range(from, to);
        return Ok(await _books.ListExpensesAsync(f, t, ct));
    }

    [HttpPost("expenses")]
    [RequirePermission("finance.write")]
    public async Task<ActionResult<ExpenseResponse>> CreateExpense(
        [FromBody] ExpenseRequest request, CancellationToken ct) =>
        ToActionResult(await _books.CreateExpenseAsync(request, ct));

    [HttpGet("gift-cards")]
    [RequirePermission("finance.read")]
    public async Task<ActionResult<IReadOnlyList<GiftCardResponse>>> GiftCards(
        CancellationToken ct) => Ok(await _books.ListGiftCardsAsync(ct));

    [HttpPost("gift-cards")]
    [RequirePermission("finance.write")]
    public async Task<ActionResult<GiftCardResponse>> IssueGiftCard(
        [FromBody] GiftCardIssueRequest request, CancellationToken ct) =>
        ToActionResult(await _books.IssueGiftCardAsync(request, ct));

    [HttpPost("gift-cards/{code}/redeem")]
    [RequirePermission("finance.write")]
    public async Task<ActionResult<GiftCardResponse>> RedeemGiftCard(string code,
        [FromBody] GiftCardRedeemRequest request, CancellationToken ct) =>
        ToActionResult(await _books.RedeemGiftCardAsync(code, request, ct));

    [HttpGet("gift-cards/{code}/validate")]
    [RequirePermission("finance.read")]
    public async Task<ActionResult> ValidateGiftCard(string code,
        [FromQuery] decimal amount, CancellationToken ct) =>
        ToActionResult(await _books.ValidateGiftCardAsync(code, amount, ct));

    [HttpGet("ageing")]
    [RequirePermission("finance.read")]
    public async Task<ActionResult<AgeingResponse>> Ageing([FromQuery] string kind = "AR",
        [FromQuery] DateOnly? asOf = null, CancellationToken ct = default) =>
        Ok(await _books.AgeingAsync(kind,
            asOf ?? DateOnly.FromDateTime(DateTime.UtcNow), ct));

    [HttpGet("dunning")]
    [RequirePermission("finance.read")]
    public async Task<ActionResult<IReadOnlyList<DunningResponse>>> Dunning(
        CancellationToken ct) => Ok(await _books.ListDunningAsync(ct));

    [HttpPost("dunning")]
    [RequirePermission("finance.write")]
    public async Task<ActionResult<DunningResponse>> CreateDunning(
        [FromBody] DunningRequest request, CancellationToken ct) =>
        ToActionResult(await _books.CreateDunningAsync(request, ct));

    [HttpGet("payment-proposals")]
    [RequirePermission("finance.read")]
    public async Task<ActionResult<IReadOnlyList<PaymentProposalResponse>>> Proposals(
        [FromQuery] string? status, CancellationToken ct) =>
        Ok(await _books.ListProposalsAsync(status, ct));

    [HttpPost("payment-proposals")]
    [RequirePermission("finance.write")]
    public async Task<ActionResult<PaymentProposalResponse>> CreateProposal(
        [FromBody] PaymentProposalRequest request, CancellationToken ct)
    {
        var actor = CurrentUserId();
        if (actor.IsFailure) return ToActionResult(actor);
        return ToActionResult(await _books.CreateProposalAsync(request, actor.Value, ct));
    }

    [HttpPost("payment-proposals/{id:guid}/decide")]
    [RequirePermission("finance.payment.approve")]
    public async Task<ActionResult<PaymentProposalResponse>> DecideProposal(Guid id,
        [FromBody] PaymentProposalDecideRequest request, CancellationToken ct)
    {
        var actor = CurrentUserId();
        if (actor.IsFailure) return ToActionResult(actor);
        return ToActionResult(await _books.DecideProposalAsync(id, request, actor.Value, ct));
    }

    [HttpPost("payment-proposals/{id:guid}/execute")]
    [RequirePermission("finance.payment.approve")]
    public async Task<ActionResult<PaymentProposalResponse>> ExecuteProposal(Guid id,
        CancellationToken ct) =>
        ToActionResult(await _books.ExecuteProposalAsync(id, ct));

    [HttpGet("statement-lines")]
    [RequirePermission("finance.read")]
    public async Task<ActionResult<IReadOnlyList<StatementLineResponse>>> StatementLines(
        [FromQuery] string? status, CancellationToken ct) =>
        Ok(await _books.ListStatementLinesAsync(status, ct));

    [HttpPost("statement-lines/import")]
    [RequirePermission("finance.write")]
    public async Task<ActionResult<StatementImportResult>> ImportStatement(
        [FromBody] StatementImportRequest request, CancellationToken ct) =>
        Ok(await _books.ImportStatementAsync(request, ct));

    [HttpPost("statement-lines/auto-match")]
    [RequirePermission("finance.write")]
    public async Task<ActionResult<AutoMatchResult>> AutoMatch(CancellationToken ct) =>
        Ok(await _books.AutoMatchStatementAsync(ct));

    [HttpPost("statement-lines/{id:guid}/match")]
    [RequirePermission("finance.write")]
    public async Task<ActionResult<StatementLineResponse>> MatchStatement(Guid id,
        [FromBody] StatementMatchRequest request, CancellationToken ct) =>
        ToActionResult(await _books.MatchStatementLineAsync(id, request, ct));

    [HttpGet("posting-failures")]
    [RequirePermission("finance.read")]
    public async Task<ActionResult<IReadOnlyList<PostingFailureResponse>>> Failures(
        [FromQuery] string? status, CancellationToken ct) =>
        Ok(await _books.ListFailuresAsync(status, ct));

    [HttpPost("posting-failures/{id:guid}/resolve")]
    [RequirePermission("finance.write")]
    public async Task<ActionResult> ResolveFailure(Guid id,
        [FromBody] ResolveFailureRequest request, CancellationToken ct)
    {
        var actor = CurrentUserId();
        if (actor.IsFailure) return ToActionResult(actor);
        return ToActionResult(await _books.ResolveFailureAsync(id, request, actor.Value, ct));
    }

    [HttpPost("budget-check")]
    [RequirePermission("finance.read")]
    public async Task<ActionResult<BudgetCheckResponse>> BudgetCheck(
        [FromBody] BudgetCheckRequest request, CancellationToken ct) =>
        Ok(await _books.BudgetCheckAsync(request, ct));

    [HttpPost("budgets/{id:guid}/check-mode")]
    [RequirePermission("finance.write")]
    public async Task<ActionResult> BudgetCheckMode(Guid id,
        [FromBody] Dictionary<string, string> body, CancellationToken ct) =>
        ToActionResult(await _books.SetBudgetCheckModeAsync(id,
            body.TryGetValue("mode", out var mode) ? mode : "WARN", ct));

    [HttpGet("account-mappings")]
    [RequirePermission("finance.read")]
    public async Task<ActionResult<IReadOnlyList<AccountMappingResponse>>> Mappings(
        CancellationToken ct) => Ok(await _books.ListMappingsAsync(ct));

    [HttpPut("account-mappings")]
    [RequirePermission("finance.write")]
    public async Task<ActionResult<AccountMappingResponse>> UpsertMapping(
        [FromBody] AccountMappingRequest request, CancellationToken ct) =>
        ToActionResult(await _books.UpsertMappingAsync(request, ct));

    /// <summary>Accounting export: GET /api/books/export/{dataset}?format=csv|json
    /// Datasets: day-book, sales-register, purchase-register, receipts,
    /// payments, expenses, receivables, payables, gst-summary.</summary>
    [HttpGet("export/{dataset}")]
    [RequirePermission("finance.export")]
    public async Task<IActionResult> Export(string dataset,
        [FromQuery] string format = "csv", [FromQuery] DateOnly? from = null,
        [FromQuery] DateOnly? to = null, CancellationToken ct = default)
    {
        var (f, t) = Range(from, to);
        var (headers, rows) = await _books.ExportAsync(dataset, f, t, ct);
        if (format.Equals("json", StringComparison.OrdinalIgnoreCase))
        {
            var objects = rows.Select(row => headers
                .Select((h, i) => (h, v: i < row.Count ? row[i] : ""))
                .ToDictionary(x => x.h, x => x.v)).ToList();
            return Content(AccountingExport.Json(new
            {
                dataset, from = f, to = t, exportedAt = DateTimeOffset.UtcNow,
                rows = objects,
            }), "application/json");
        }
        return Content(AccountingExport.ToCsv(headers, rows), "text/csv");
    }

    /// <summary>Accounting import: POST /api/books/import/{type} with
    /// idempotencyKey + rows. Types: opening-balances, account-mappings,
    /// payment-confirmations, receipt-confirmations.</summary>
    [HttpPost("import/{type}")]
    [RequirePermission("finance.write")]
    public async Task<ActionResult<AccountingImportResult>> Import(string type,
        [FromBody] AccountingImportRequest request, CancellationToken ct) =>
        ToActionResult(await _books.ImportAsync(type, request, ct));

    [HttpGet("import-logs")]
    [RequirePermission("finance.read")]
    public async Task<ActionResult<IReadOnlyList<AccountingImportLogResponse>>> ImportLogs(
        CancellationToken ct) => Ok(await _books.ListImportLogsAsync(ct));
}
