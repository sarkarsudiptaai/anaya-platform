using Anaya.Planning.Domain;

namespace Anaya.Planning.Application;

public sealed record CreatePlanRequest(string PlanType, string Period, Guid? StoreId);

public sealed record UpdatePlanRequest(string Period, Guid? StoreId);

public sealed record PlanResponse(Guid Id, string PlanType, string Period,
    Guid? StoreId, string Status,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, int Version)
{
    public static PlanResponse From(Plan e) => new(e.Id, e.PlanType, e.Period,
        e.StoreId, e.Status, e.CreatedAt, e.UpdatedAt, e.Version);
}
