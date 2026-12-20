using Anaya.Warehouse.Domain;

namespace Anaya.Warehouse.Application;

public sealed record CreatePickRequest(Guid OrderId, Guid WarehouseId, Guid? Picker);

public sealed record AddPickLineRequest(Guid SkuId, Guid LocationId, decimal QtyPicked);

public sealed record PickResponse(Guid Id, Guid OrderId, Guid WarehouseId, string Status,
    Guid? Picker, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, int Version)
{
    public static PickResponse From(Pick e) => new(e.Id, e.OrderId, e.WarehouseId, e.Status,
        e.Picker, e.CreatedAt, e.UpdatedAt, e.Version);
}

public sealed record PickLineResponse(Guid Id, Guid PickId, Guid SkuId, Guid LocationId,
    decimal QtyPicked, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, int Version,
    decimal? QtyOrdered = null, string? CartonCode = null, bool IsShortPick = false)
{
    public static PickLineResponse From(PickLine e) => new(e.Id, e.PickId, e.SkuId,
        e.LocationId, e.QtyPicked, e.CreatedAt, e.UpdatedAt, e.Version,
        e.QtyOrdered, e.CartonCode, e.IsShortPick);
}

/// <summary>One handheld scan against a pick (S-E6.5): location first
/// (code or id), then product — wrong location/product is blocked.</summary>
public sealed record ScanPickRequest(Guid SkuId, decimal Qty,
    Guid? LocationId = null, string? LocationCode = null,
    decimal? QtyOrdered = null, string? CartonCode = null,
    Guid? ExpectedSkuId = null);

public sealed record ScanPickResponse(PickLineResponse Line, bool IsShortPick,
    string? ShortPickPrompt);
