using Anaya.Production.Domain;

namespace Anaya.Production.Application;

public sealed record WorkCentreResponse(Guid Id, string Code, string Name,
    decimal? CapacityPerDay, string? CalendarJson,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, int Version)
{
    public static WorkCentreResponse From(WorkCentre w) =>
        new(w.Id, w.Code, w.Name, w.CapacityPerDay, w.CalendarJson,
            w.CreatedAt, w.UpdatedAt, w.Version);
}

public sealed record CreateWorkCentreRequest(string Code, string Name,
    decimal? CapacityPerDay, string? CalendarJson);

public sealed record UpdateWorkCentreRequest(string Name,
    decimal? CapacityPerDay, string? CalendarJson);
