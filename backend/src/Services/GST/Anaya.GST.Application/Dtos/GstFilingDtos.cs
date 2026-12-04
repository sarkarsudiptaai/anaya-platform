using Anaya.GST.Domain;

namespace Anaya.GST.Application;

public sealed record CreateGstFilingRequest(string ReturnType, string Period);

public sealed record UpdateGstFilingRequest(string Period);

public sealed record GstFilingResponse(Guid Id, string ReturnType, string Period,
    string Status, DateTimeOffset? FiledAt,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, int Version)
{
    public static GstFilingResponse From(GstFiling e) => new(e.Id, e.ReturnType,
        e.Period, e.Status, e.FiledAt, e.CreatedAt, e.UpdatedAt, e.Version);
}
