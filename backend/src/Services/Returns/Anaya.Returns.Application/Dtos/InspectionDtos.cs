using Anaya.Returns.Domain;

namespace Anaya.Returns.Application;

public sealed record CreateInspectionRequest(Guid Inspector, string Result, string? Remarks);

public sealed record InspectionResponse(Guid Id, Guid ReturnId, Guid Inspector, string Result,
    string? Remarks, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, int Version)
{
    public static InspectionResponse From(Inspection e) => new(e.Id, e.ReturnId, e.Inspector,
        e.Result, e.Remarks, e.CreatedAt, e.UpdatedAt, e.Version);
}
