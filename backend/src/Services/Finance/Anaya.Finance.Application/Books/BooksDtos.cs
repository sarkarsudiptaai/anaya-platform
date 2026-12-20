using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Anaya.Finance.Application.Books;

// Slice 12 DTOs + the accounting integration point's vendor-neutral
// export formatting (Babi: "We will keep integration point for accounting
// data for importing and exporting"). CSV/JSON only, no external package
// named; account mappings align Anaya codes to external codes on export.

public sealed record BooksSummaryResponse(DateOnly From, DateOnly To,
    decimal Sales, decimal Purchases, decimal Expenses, decimal Cogs,
    decimal CashBalance, decimal BankBalance, decimal GstOutput, decimal GstInput,
    decimal PayablesOutstanding, decimal ReceivablesOutstanding,
    decimal GiftCardLiability, decimal LoyaltyLiability,
    int OpenPostingFailures, int UnmatchedStatementLines, int SettlementQueueOpen);

public sealed record DayBookLineResponse(string AccountCode, string AccountName,
    decimal Debit, decimal Credit);
public sealed record DayBookEntryResponse(Guid Id, string EntryNumber, DateOnly EntryDate,
    string SourceType, Guid SourceId, string Status, string? Narration,
    IReadOnlyList<DayBookLineResponse> Lines);

public sealed record PeriodResponse(Guid Id, string Period, string Status,
    Guid? ClosedBy, DateTimeOffset? ClosedAt);
public sealed record YearEndSummaryResponse(int Year, decimal Sales, decimal Purchases,
    decimal Expenses, decimal Cogs, decimal NetSurplus,
    IReadOnlyList<AccountBalanceResponse> CarryForward);
public sealed record AccountBalanceResponse(string AccountCode, string AccountName,
    string AccountType, decimal Debit, decimal Credit, decimal Balance);

public sealed record ExpenseRequest(string Category, decimal Amount, string Method,
    DateOnly ExpenseDate, Guid? StoreId, string? Note, string? Reference);
public sealed record ExpenseResponse(Guid Id, string Category, decimal Amount,
    string Method, DateOnly ExpenseDate, Guid? StoreId, string? Note, string? Reference);

public sealed record GiftCardIssueRequest(string Code, decimal Amount, string Method,
    DateOnly? ExpiresOn, Guid? CustomerId);
public sealed record GiftCardRedeemRequest(decimal Amount, Guid? SaleId, string? Reference);
public sealed record GiftCardResponse(Guid Id, string Code, decimal IssuedAmount,
    decimal Balance, string Status, DateOnly? ExpiresOn, Guid? CustomerId);

public sealed record AgeingRowResponse(Guid Id, string Kind, Guid? PartyId,
    decimal Amount, decimal Paid, decimal Outstanding, DateOnly DueDate, string Bucket,
    string Status);
public sealed record AgeingResponse(string Kind, DateOnly AsOf,
    IReadOnlyDictionary<string, decimal> Buckets, IReadOnlyList<AgeingRowResponse> Rows);

public sealed record DunningRequest(Guid ReceivableId, string Channel, string Note);
public sealed record DunningResponse(Guid Id, Guid ReceivableId, string Channel,
    string Note, decimal AmountDue, DateTimeOffset CreatedAt);

public sealed record PaymentProposalRequest(Guid PayableId, decimal GrossAmount,
    decimal TdsAmount, string Method);
public sealed record PaymentProposalDecideRequest(bool Approve, string? Note);
public sealed record PaymentProposalResponse(Guid Id, Guid PayableId, decimal GrossAmount,
    decimal TdsAmount, decimal NetAmount, string Method, string Status,
    Guid ProposedBy, Guid? DecidedBy, Guid? PaymentId);

public sealed record StatementLineImportRow(DateOnly StatementDate, decimal Amount,
    string? Reference, string? Narration, string? ImportKey);
public sealed record StatementImportRequest(Guid? BankAccountId,
    IReadOnlyList<StatementLineImportRow> Rows);
public sealed record StatementImportResult(int Received, int Imported, int Duplicates);
public sealed record StatementLineResponse(Guid Id, DateOnly StatementDate, decimal Amount,
    string? Reference, string? Narration, string Status, Guid? MatchedSettlementId,
    Guid? MatchedPaymentId, string? MatchNote);
public sealed record StatementMatchRequest(Guid? SettlementId, Guid? PaymentId, string? Note);
public sealed record AutoMatchResult(int Matched, int StillUnmatched);

public sealed record PostingFailureResponse(Guid Id, string SourceType, Guid SourceId,
    string Reason, string Status, int RetryCount, DateTimeOffset CreatedAt);
public sealed record ResolveFailureRequest(string? Note, bool Ignore);

public sealed record BudgetCheckRequest(string FiscalYear, string Module, decimal Amount,
    string? Purpose);
public sealed record BudgetCheckResponse(bool Allowed, string Mode, decimal BudgetAmount,
    decimal AlreadySpent, decimal Requested, string Message);

public sealed record AccountMappingRequest(string AnayaCode, string ExternalCode,
    string? ExternalName);
public sealed record AccountMappingResponse(Guid Id, string AnayaCode, string ExternalCode,
    string? ExternalName);

public sealed record AccountingImportRow(Dictionary<string, string> Fields);
public sealed record AccountingImportRequest(string IdempotencyKey,
    IReadOnlyList<AccountingImportRow> Rows);
public sealed record AccountingImportRowResult(int Row, bool Accepted, string? Reason);
public sealed record AccountingImportResult(Guid LogId, string ImportType, bool Replay,
    int Received, int Accepted, int Rejected,
    IReadOnlyList<AccountingImportRowResult> Rows);
public sealed record AccountingImportLogResponse(Guid Id, string ImportType,
    string IdempotencyKey, int RowsReceived, int RowsAccepted, int RowsRejected,
    DateTimeOffset CreatedAt);

/// <summary>Vendor-neutral CSV rendering for accounting export datasets.</summary>
public static class AccountingExport
{
    public static string ToCsv(IReadOnlyList<string> headers,
        IReadOnlyList<IReadOnlyList<string>> rows)
    {
        var sb = new StringBuilder();
        sb.AppendLine(string.Join(",", headers.Select(Escape)));
        foreach (var row in rows)
            sb.AppendLine(string.Join(",", row.Select(Escape)));
        return sb.ToString();
    }

    public static string Money(decimal value) =>
        value.ToString("0.00", CultureInfo.InvariantCulture);

    public static string Json(object value) =>
        JsonSerializer.Serialize(value, new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            WriteIndented = true,
        });

    private static string Escape(string? value)
    {
        var v = value ?? string.Empty;
        return v.Contains(',') || v.Contains('"') || v.Contains('\n')
            ? "\"" + v.Replace("\"", "\"\"") + "\""
            : v;
    }
}
