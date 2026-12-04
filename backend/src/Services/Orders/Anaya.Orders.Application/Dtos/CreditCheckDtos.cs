using Anaya.Orders.Domain;

namespace Anaya.Orders.Application;

public sealed record RunCreditCheckRequest(Guid OrderId, decimal? RequestedAmount);

public sealed record CreditCheckResponse(Guid Id, Guid B2bCustomerId, Guid OrderId,
    decimal RequestedAmount, string Result, DateTimeOffset CheckedAt,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, int Version)
{
    public static CreditCheckResponse From(CreditCheck e) => new(e.Id, e.B2bCustomerId,
        e.OrderId, e.RequestedAmount, e.Result, e.CheckedAt, e.CreatedAt, e.UpdatedAt,
        e.Version);
}
