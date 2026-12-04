using Anaya.Production.Domain;

namespace Anaya.Production.Application;

public sealed record QcInspectionResponse(Guid Id, string ReferenceType, Guid ReferenceId,
    Guid? Inspector, string Result, string? Remarks, DateTimeOffset CreatedAt)
{
    public static QcInspectionResponse From(QcInspection q) =>
        new(q.Id, q.ReferenceType, q.ReferenceId, q.Inspector, q.Result, q.Remarks, q.CreatedAt);
}

public sealed record RecordQcInspectionRequest(string ReferenceType, Guid ReferenceId,
    Guid? Inspector, string Result, string? Remarks);
