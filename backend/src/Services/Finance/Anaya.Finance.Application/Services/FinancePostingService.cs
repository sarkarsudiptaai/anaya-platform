using System.Text.Json;
using Anaya.Finance.Domain;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Finance.Application.Services;

/// <summary>
/// Slice 12 simple traditional posting: fixed templates (PostingTemplates)
/// become balanced day-book entries against the flat traditional ledger
/// heads, auto-created on first use. Idempotent per (source type, source id):
/// a redelivered event returns the existing entry. A closed/locked period or
/// an unbalanced/empty template refuses and the caller cases it in the
/// failed-posting queue — never a silent skip, never a guessed leg.
/// The caller saves; inbox + entry + outbox commit together.
/// </summary>
public sealed class FinancePostingService
{
    private readonly IFinanceDbContext _db;
    private readonly IOutboxWriter _outbox;
    private readonly Dictionary<string, GlAccount> _accountCache = new();

    public FinancePostingService(IFinanceDbContext db, IOutboxWriter outbox)
    {
        _db = db;
        _outbox = outbox;
    }

    public async Task<GlAccount> EnsureAccountAsync(string code, CancellationToken ct)
    {
        if (_accountCache.TryGetValue(code, out var cached)) return cached;
        var existing = await _db.GlAccounts.FirstOrDefaultAsync(a => a.Code == code, ct);
        if (existing is not null)
        {
            _accountCache[code] = existing;
            return existing;
        }
        var known = TraditionalAccounts.All.FirstOrDefault(a => a.Code == code);
        var created = GlAccount.Create(code, known.Name ?? code,
            known.Type ?? GlAccount.Expense, null);
        var account = created.Value!;
        _db.GlAccounts.Add(account);
        _accountCache[code] = account;
        return account;
    }

    /// <summary>Seeds the flat traditional heads (idempotent).</summary>
    public async Task EnsureTraditionalAccountsAsync(CancellationToken ct)
    {
        foreach (var (code, _, _) in TraditionalAccounts.All)
            await EnsureAccountAsync(code, ct);
    }

    public async Task<Result<JournalEntry>> PostAsync(string sourceType, Guid sourceId,
        DateOnly entryDate, string narration, IReadOnlyList<PostingLine> lines,
        CancellationToken ct, Guid tenantId = default)
    {
        var existing = await _db.JournalEntries.FirstOrDefaultAsync(
            e => e.SourceType == sourceType && e.SourceId == sourceId
                 && e.Status != JournalEntry.Draft, ct);
        if (existing is not null) return Result<JournalEntry>.Success(existing);

        var clean = PostingTemplates.Clean(lines);
        if (!PostingTemplates.Balances(clean))
            return Result<JournalEntry>.Failure(Errors.Validation(
                $"Posting for {sourceType} {sourceId} does not balance or is empty " +
                $"(debits {clean.Sum(l => l.Debit)}, credits {clean.Sum(l => l.Credit)}); " +
                "the snapshot is incomplete and no leg was guessed."));

        var periodCode = FinancePeriod.PeriodOf(entryDate);
        var period = await _db.FinancePeriods.FirstOrDefaultAsync(p => p.Period == periodCode, ct);
        if (period is not null && !period.AllowsPosting)
            return Result<JournalEntry>.Failure(Errors.Validation(
                $"Period {periodCode} is {period.Status}; posting refused (back-dating control)."));

        var entryNumber = $"JE-{entryDate:yyyyMMdd}-{sourceId.ToString("N")[..8]}-{sourceType}";
        if (entryNumber.Length > 64) entryNumber = entryNumber[..64];
        var created = JournalEntry.Create(entryNumber, entryDate, sourceType, sourceId,
            narration, $"{sourceType}:{sourceId}");
        if (created.IsFailure) return Result<JournalEntry>.Failure(created.Error!);
        var entry = created.Value!;
        if (tenantId != Guid.Empty) entry.TenantId = tenantId;
        _db.JournalEntries.Add(entry);

        foreach (var line in clean)
        {
            var account = await EnsureAccountAsync(line.AccountCode, ct);
            if (tenantId != Guid.Empty && account.TenantId == Guid.Empty)
                account.TenantId = tenantId;
            var jl = JournalLine.Create(entry.Id, account.Id, line.Debit, line.Credit);
            if (jl.IsFailure) return Result<JournalEntry>.Failure(jl.Error!);
            var journalLine = jl.Value!;
            if (tenantId != Guid.Empty) journalLine.TenantId = tenantId;
            _db.JournalLines.Add(journalLine);
        }

        var posted = entry.Post(clean.Sum(l => l.Debit), clean.Sum(l => l.Credit));
        if (posted.IsFailure) return Result<JournalEntry>.Failure(posted.Error!);

        await _outbox.AddAsync("JournalEntry", entry.Id, nameof(JournalEntryPosted),
            new JournalEntryPosted(tenantId, entry.Id, sourceType, sourceId,
                clean.Sum(l => l.Debit), clean.Sum(l => l.Credit),
                DateTimeOffset.UtcNow), ct);
        return Result<JournalEntry>.Success(entry);
    }

    /// <summary>Reverses the posted entry for a source (void path): new entry
    /// with legs swapped, original marked REVERSED. Posted entries themselves
    /// are never edited.</summary>
    public async Task<Result<JournalEntry>> ReverseSourceAsync(string sourceType,
        Guid sourceId, DateOnly entryDate, string narration, CancellationToken ct,
        Guid tenantId = default)
    {
        var original = await _db.JournalEntries.FirstOrDefaultAsync(
            e => e.SourceType == sourceType && e.SourceId == sourceId
                 && e.Status == JournalEntry.Posted, ct);
        if (original is null)
            return Result<JournalEntry>.Failure(Errors.Validation(
                $"No posted {sourceType} entry for {sourceId} to reverse."));
        var lines = await _db.JournalLines
            .Where(l => l.JournalEntryId == original.Id).ToListAsync(ct);
        var accounts = await _db.GlAccounts
            .Where(a => lines.Select(l => l.GlAccountId).Contains(a.Id))
            .ToDictionaryAsync(a => a.Id, a => a.Code, ct);
        var swapped = lines.Select(l => new PostingLine(
            accounts.TryGetValue(l.GlAccountId, out var code) ? code : "EXPENSE",
            l.Credit, l.Debit)).ToList();
        var reversal = await PostAsync(sourceType + "_REVERSAL", sourceId, entryDate,
            narration, swapped, ct, tenantId);
        if (reversal.IsFailure) return reversal;
        reversal.Value!.SetReversalOf(original.Id);
        original.Reverse();
        await _outbox.AddAsync("JournalEntry", original.Id, nameof(JournalEntryReversed),
            new JournalEntryReversed(tenantId, original.Id, sourceType, sourceId,
                DateTimeOffset.UtcNow), ct);
        return reversal;
    }

    /// <summary>Cases a failed posting in the visible queue (deduped while open).</summary>
    public async Task<PostingFailure> CaseFailureAsync(string sourceType, Guid sourceId,
        string reason, object? payload, CancellationToken ct, Guid tenantId = default)
    {
        var open = await _db.PostingFailures.FirstOrDefaultAsync(
            f => f.SourceType == sourceType && f.SourceId == sourceId
                 && f.Status == PostingFailure.Open, ct);
        if (open is not null)
        {
            open.RecordRetry(reason);
            return open;
        }
        var failure = PostingFailure.Create(sourceType, sourceId, reason,
            payload is null ? null : JsonSerializer.Serialize(payload));
        if (tenantId != Guid.Empty) failure.TenantId = tenantId;
        _db.PostingFailures.Add(failure);
        await _outbox.AddAsync("PostingFailure", failure.Id, nameof(FinancePostingFailed),
            new FinancePostingFailed(tenantId, failure.Id, sourceType, sourceId, reason,
                DateTimeOffset.UtcNow), ct);
        return failure;
    }

    /// <summary>Posts or cases: the consumer one-liner.</summary>
    public async Task PostOrCaseAsync(string sourceType, Guid sourceId, DateOnly date,
        string narration, IReadOnlyList<PostingLine> lines, object payload,
        CancellationToken ct, Guid tenantId = default)
    {
        var result = await PostAsync(sourceType, sourceId, date, narration, lines, ct, tenantId);
        if (result.IsFailure)
            await CaseFailureAsync(sourceType, sourceId, result.Error!.Message, payload, ct, tenantId);
    }
}
