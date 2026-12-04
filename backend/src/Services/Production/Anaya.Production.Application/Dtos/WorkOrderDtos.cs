using Anaya.Production.Domain;

namespace Anaya.Production.Application;

public sealed record WorkOrderResponse(Guid Id, string WoNumber, Guid BomId, Guid FgSkuId,
    Guid StoreId, decimal QtyPlanned, decimal QtyProduced, string Status,
    DateTimeOffset PlannedStart, DateTimeOffset? PlannedEnd, string? IdempotencyKey,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, int Version)
{
    public static WorkOrderResponse From(WorkOrder w) =>
        new(w.Id, w.WoNumber, w.BomId, w.FgSkuId, w.StoreId, w.QtyPlanned, w.QtyProduced,
            w.Status, w.PlannedStart, w.PlannedEnd, w.IdempotencyKey,
            w.CreatedAt, w.UpdatedAt, w.Version);
}

public sealed record CreateWorkOrderRequest(string WoNumber, Guid BomId, Guid FgSkuId,
    Guid StoreId, decimal QtyPlanned, DateTimeOffset PlannedStart,
    DateTimeOffset? PlannedEnd, string? IdempotencyKey);
