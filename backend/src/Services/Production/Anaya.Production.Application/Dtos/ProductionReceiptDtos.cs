using Anaya.Production.Domain;

namespace Anaya.Production.Application;

public sealed record ProductionReceiptResponse(Guid Id, Guid WoId, Guid FgSkuId,
    decimal QtyReceived, Guid? BatchId, DateTimeOffset CreatedAt)
{
    public static ProductionReceiptResponse From(ProductionReceipt r) =>
        new(r.Id, r.WoId, r.FgSkuId, r.QtyReceived, r.BatchId, r.CreatedAt);
}

public sealed record PostProductionReceiptRequest(Guid WoId, Guid FgSkuId,
    decimal QtyReceived, Guid? BatchId);
