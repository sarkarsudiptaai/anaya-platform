using Anaya.Exceptions.Domain;

namespace Anaya.Exceptions.Application;

public sealed record CreateExceptionCaseRequest(string CaseNumber, string SourceType,
    Guid SourceId, string Title, Guid? AssignedTo);

public sealed record UpdateExceptionCaseRequest(string Title);

public sealed record AssignExceptionCaseRequest(Guid AssignedTo);

public sealed record ExceptionCaseResponse(Guid Id, string CaseNumber, string SourceType,
    Guid SourceId, string Title, string Status, Guid? AssignedTo,
    DateTimeOffset OpenedAt, DateTimeOffset? ClosedAt,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, int Version)
{
    public static ExceptionCaseResponse From(ExceptionCase e) => new(e.Id, e.CaseNumber,
        e.SourceType, e.SourceId, e.Title, e.Status, e.AssignedTo, e.OpenedAt,
        e.ClosedAt, e.CreatedAt, e.UpdatedAt, e.Version);
}
