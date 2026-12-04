using Anaya.Exceptions.Domain;

namespace Anaya.Exceptions.Application;

public sealed record AddCaseNoteRequest(Guid CaseId, Guid Author, string Note);

public sealed record CaseNoteResponse(Guid Id, Guid CaseId, Guid Author, string Note,
    DateTimeOffset CreatedAt)
{
    public static CaseNoteResponse From(CaseNote e) => new(e.Id, e.CaseId, e.Author,
        e.Note, e.CreatedAt);
}
