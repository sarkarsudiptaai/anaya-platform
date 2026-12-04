using Anaya.Shared.Kernel;

namespace Anaya.Exceptions.Domain;

/// <summary>
/// A note on an exception case. Append-only: the DDL carries no updated_at
/// and no version, so a note is never edited and never deleted. The author
/// is the person who wrote it (the JWT sub claim, passed in by the caller).
/// </summary>
public sealed class CaseNote : IHasTenant, IHasCreatedAt
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid CaseId { get; private set; }
    public Guid Author { get; private set; }
    public string Note { get; private set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; set; }

    // EF Core.
    private CaseNote()
    {
    }

    private CaseNote(Guid caseId, Guid author, string note)
    {
        Id = Guid.NewGuid();
        CaseId = caseId;
        Author = author;
        Note = note;
    }

    public static Result<CaseNote> Create(Guid caseId, Guid author, string note)
    {
        if (caseId == Guid.Empty)
        {
            return Result<CaseNote>.Failure(Errors.Validation(
                "CaseId is required."));
        }

        if (author == Guid.Empty)
        {
            return Result<CaseNote>.Failure(Errors.Validation(
                "Author is required."));
        }

        if (string.IsNullOrWhiteSpace(note))
        {
            return Result<CaseNote>.Failure(Errors.Validation(
                "Note is required."));
        }

        return Result<CaseNote>.Success(new CaseNote(caseId, author, note.Trim()));
    }
}
