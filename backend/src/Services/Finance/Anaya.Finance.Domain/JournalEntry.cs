using Anaya.Shared.Kernel;

namespace Anaya.Finance.Domain;

/// <summary>
/// Header of one double-entry journal entry. Money only — the inventory
/// ledger is quantities-only and the journal is money-only; the two never
/// mix in one row. The entry itself carries no totals: the lines are
/// separate rows, and the totals are re-derived from them whenever they are
/// needed (the Orders pattern). A posted entry is append-only — it is never
/// edited and never deleted. A correction is a reversing entry: the caller
/// creates a new journal entry with the debits and credits swapped, with
/// SourceType "JOURNAL_REVERSAL" and SourceId = this entry's id (SourceType
/// is free text in the DDL, so the link is a convention, not a column —
/// the DDL carries no reversal fields, and none are invented here).
/// </summary>
public sealed class JournalEntry : IAuditable
{
    public const string Draft = "DRAFT";
    public const string Posted = "POSTED";
    public const string Reversed = "REVERSED";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public string EntryNumber { get; private set; } = string.Empty;
    public DateOnly EntryDate { get; private set; }
    public string SourceType { get; private set; } = string.Empty;
    public Guid SourceId { get; private set; }
    public string Status { get; private set; } = Draft;
    public string? Narration { get; private set; }
    public string? IdempotencyKey { get; private set; }
    /// <summary>Slice 12: when this entry reverses another, its id.</summary>
    public Guid? ReversalOfId { get; private set; }
    public void SetReversalOf(Guid originalId) => ReversalOfId = originalId;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // EF Core.
    private JournalEntry()
    {
    }

    private JournalEntry(string entryNumber, DateOnly entryDate, string sourceType,
        Guid sourceId, string? narration, string? idempotencyKey)
    {
        Id = Guid.NewGuid();
        EntryNumber = entryNumber;
        EntryDate = entryDate;
        SourceType = sourceType;
        SourceId = sourceId;
        Narration = narration;
        IdempotencyKey = idempotencyKey;
    }

    public static Result<JournalEntry> Create(string entryNumber, DateOnly entryDate,
        string sourceType, Guid sourceId, string? narration, string? idempotencyKey)
    {
        if (string.IsNullOrWhiteSpace(entryNumber))
        {
            return Result<JournalEntry>.Failure(Errors.Validation("EntryNumber is required."));
        }

        if (entryDate == default)
        {
            return Result<JournalEntry>.Failure(Errors.Validation("EntryDate is required."));
        }

        if (string.IsNullOrWhiteSpace(sourceType))
        {
            return Result<JournalEntry>.Failure(Errors.Validation("SourceType is required."));
        }

        if (sourceId == Guid.Empty)
        {
            return Result<JournalEntry>.Failure(Errors.Validation("SourceId is required."));
        }

        return Result<JournalEntry>.Success(new JournalEntry(entryNumber.Trim(), entryDate,
            sourceType.Trim(), sourceId, narration?.Trim(),
            string.IsNullOrWhiteSpace(idempotencyKey) ? null : idempotencyKey.Trim()));
    }

    /// <summary>Editable fields, DRAFT only — a posted entry never changes.</summary>
    public Result Update(string? narration, DateOnly entryDate)
    {
        if (Status != Draft)
        {
            return Result.Failure(Errors.Validation(
                "Only a DRAFT journal entry can be updated."));
        }

        if (entryDate == default)
        {
            return Result.Failure(Errors.Validation("EntryDate is required."));
        }

        Narration = narration?.Trim();
        EntryDate = entryDate;
        return Result.Success();
    }

    /// <summary>
    /// Posts a DRAFT entry. The totals come from the handler, which sums the
    /// entry's lines: the entry itself holds no lines and no totals, so the
    /// balance rule (debits = credits, and something actually moves) is
    /// enforced here, on the totals the caller computed.
    /// </summary>
    public Result Post(decimal totalDebit, decimal totalCredit)
    {
        if (Status != Draft)
        {
            return Result.Failure(Errors.Validation(
                "Only a DRAFT journal entry can be posted."));
        }

        if (totalDebit <= 0 || totalCredit <= 0)
        {
            return Result.Failure(Errors.Validation(
                "A journal entry cannot be posted with no lines."));
        }

        if (totalDebit != totalCredit)
        {
            return Result.Failure(Errors.Validation(
                $"Journal entry does not balance: debits {totalDebit} != credits {totalCredit}."));
        }

        Status = Posted;
        return Result.Success();
    }

    /// <summary>
    /// Marks a POSTED entry REVERSED. This only changes the status — the
    /// reversing entry itself is a separate journal entry created by the
    /// caller (see the class comment).
    /// </summary>
    public Result Reverse()
    {
        if (Status != Posted)
        {
            return Result.Failure(Errors.Validation(
                "Only a POSTED journal entry can be reversed."));
        }

        Status = Reversed;
        return Result.Success();
    }
}
