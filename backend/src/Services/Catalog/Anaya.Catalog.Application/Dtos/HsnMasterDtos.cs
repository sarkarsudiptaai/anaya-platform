using Anaya.Catalog.Domain;

namespace Anaya.Catalog.Application;

public sealed record HsnMasterResponse(Guid Id, string HsnCode, string? Description, decimal? GstRate,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, int Version)
{
    public static HsnMasterResponse From(HsnMaster h) =>
        new(h.Id, h.HsnCode, h.Description, h.GstRate, h.CreatedAt, h.UpdatedAt, h.Version);
}

public sealed record CreateHsnMasterRequest(string HsnCode, string? Description, decimal? GstRate);
