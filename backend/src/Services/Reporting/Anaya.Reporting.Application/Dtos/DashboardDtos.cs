using Anaya.Reporting.Domain;

namespace Anaya.Reporting.Application;

public sealed record CreateDashboardRequest(string Name, string OwnerType, string OwnerId,
    bool IsDefault);

public sealed record UpdateDashboardRequest(string Name, bool IsDefault);

public sealed record DashboardResponse(Guid Id, string Name, string OwnerType,
    string OwnerId, bool IsDefault, Guid? CreatedBy, DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt, int Version)
{
    public static DashboardResponse From(Dashboard e) => new(e.Id, e.Name, e.OwnerType,
        e.OwnerId, e.IsDefault, e.CreatedBy, e.CreatedAt, e.UpdatedAt, e.Version);
}
