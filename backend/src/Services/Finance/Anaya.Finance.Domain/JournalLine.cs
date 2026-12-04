using Anaya.Shared.Kernel;

namespace Anaya.Finance.Domain;

/// <summary>
/// One debit or credit line of a journal entry. A line is never both: the
/// DDL CHECK is (debit = 0 OR credit = 0). This entity is stricter than the
/// DDL in one way — exactly one side must be positive, so a 0/0 line, which
/// posts nothing, is rejected here rather than stored. Lines are never
/// edited: they are removed and re-added (the POS precedent), and only
/// while the entry is DRAFT — the handler enforces the DRAFT gate, this
/// entity enforces the shape of one line.
/// </summary>
public sealed class JournalLine : IAuditable
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid JournalEntryId { get; private set; }
    public Guid GlAccountId { get; private set; }
    public decimal Debit { get; private set; }
    public decimal Credit { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // EF Core.
    private JournalLine()
    {
    }

    private JournalLine(Guid journalEntryId, Guid glAccountId, decimal debit, decimal credit)
    {
        Id = Guid.NewGuid();
        JournalEntryId = journalEntryId;
        GlAccountId = glAccountId;
        Debit = debit;
        Credit = credit;
    }

    public static Result<JournalLine> Create(Guid journalEntryId, Guid glAccountId,
        decimal debit, decimal credit)
    {
        if (journalEntryId == Guid.Empty)
        {
            return Result<JournalLine>.Failure(Errors.Validation("JournalEntryId is required."));
        }

        if (glAccountId == Guid.Empty)
        {
            return Result<JournalLine>.Failure(Errors.Validation("GlAccountId is required."));
        }

        if (debit < 0 || credit < 0)
        {
            return Result<JournalLine>.Failure(Errors.Validation(
                "Debit and Credit must not be negative."));
        }

        if ((debit > 0) == (credit > 0))
        {
            return Result<JournalLine>.Failure(Errors.Validation(
                "A journal line must be a debit or a credit, not both and not neither."));
        }

        return Result<JournalLine>.Success(new JournalLine(journalEntryId, glAccountId,
            debit, credit));
    }
}
