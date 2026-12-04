using Anaya.GST.Domain;

namespace Anaya.GST.Application;

public sealed record CreateReconciliationRequest(string ReconType, string Period);

public sealed record MarkDifferenceRequest(decimal DifferenceAmount);

public sealed record ReconciliationResponse(Guid Id, string ReconType, string Period,
    string Status, decimal DifferenceAmount, Guid? ResolvedBy,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, int Version)
{
    public static ReconciliationResponse From(Reconciliation e) => new(e.Id,
        e.ReconType, e.Period, e.Status, e.DifferenceAmount, e.ResolvedBy,
        e.CreatedAt, e.UpdatedAt, e.Version);
}
