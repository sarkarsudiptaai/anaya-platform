using Anaya.GST.Domain;

namespace Anaya.GST.Application;

public sealed record CreateEWayBillRequest(string DocumentType, Guid DocumentId,
    string? EwbNumber, DateTimeOffset? ValidFrom, DateTimeOffset? ValidTo);

public sealed record EWayBillResponse(Guid Id, string DocumentType, Guid DocumentId,
    string? EwbNumber, DateTimeOffset? ValidFrom, DateTimeOffset? ValidTo,
    string Status,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, int Version)
{
    public static EWayBillResponse From(EWayBill e) => new(e.Id, e.DocumentType,
        e.DocumentId, e.EwbNumber, e.ValidFrom, e.ValidTo, e.Status,
        e.CreatedAt, e.UpdatedAt, e.Version);
}
