using Anaya.Customer.Domain;

namespace Anaya.Customer.Application;

public sealed record LoyaltyTransactionResponse(Guid Id, Guid LoyaltyAccountId, Guid? SaleId,
    int PointsDelta, string TxnType, DateTimeOffset CreatedAt)
{
    public static LoyaltyTransactionResponse From(LoyaltyTransaction e) => new(e.Id,
        e.LoyaltyAccountId, e.SaleId, e.PointsDelta, e.TxnType, e.CreatedAt);
}
