using Anaya.Inventory.Domain;

namespace Anaya.Inventory.Application;

public sealed record CreateBatchRequest(Guid SkuId, string BatchCode,
    DateOnly? ManufacturingDate, DateOnly? ExpiryDate);

public sealed record UpdateBatchStatusRequest(string Status);

public sealed record BatchResponse(Guid Id, Guid SkuId, string BatchCode,
    DateOnly? ManufacturingDate, DateOnly? ExpiryDate, string Status,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, int Version)
{
    public static BatchResponse From(Batch e) => new(e.Id, e.SkuId, e.BatchCode,
        e.ManufacturingDate, e.ExpiryDate, e.Status, e.CreatedAt, e.UpdatedAt, e.Version);
}
