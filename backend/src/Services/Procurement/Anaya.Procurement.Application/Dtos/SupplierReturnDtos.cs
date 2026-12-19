using Anaya.Procurement.Domain;

namespace Anaya.Procurement.Application;

public sealed record SupplierReturnResponse(Guid Id, Guid GrnId, Guid StoreId, Guid SkuId,
    decimal Qty, string ReasonCode, string Status,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, int Version)
{
    public static SupplierReturnResponse From(SupplierReturn r) =>
        new(r.Id, r.GrnId, r.StoreId, r.SkuId, r.Qty, r.ReasonCode, r.Status,
            r.CreatedAt, r.UpdatedAt, r.Version);
}

public sealed record CreateSupplierReturnRequest(Guid GrnId, Guid SkuId, decimal Qty, string ReasonCode);
