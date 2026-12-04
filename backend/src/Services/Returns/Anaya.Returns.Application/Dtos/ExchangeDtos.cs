using Anaya.Returns.Domain;

namespace Anaya.Returns.Application;

public sealed record CreateExchangeRequest(Guid NewSkuId, decimal Qty, decimal PriceDifference);

public sealed record ExchangeResponse(Guid Id, Guid ReturnId, Guid NewSkuId, decimal Qty,
    decimal PriceDifference, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, int Version)
{
    public static ExchangeResponse From(Exchange e) => new(e.Id, e.ReturnId, e.NewSkuId,
        e.Qty, e.PriceDifference, e.CreatedAt, e.UpdatedAt, e.Version);
}
