using Anaya.Customer.Domain;

namespace Anaya.Customer.Application;

public sealed record LoyaltyTransactionResponse(Guid Id, Guid LoyaltyAccountId, Guid? SaleId,
    int PointsDelta, string TxnType, DateTimeOffset CreatedAt,
    int? BalanceAfter = null, string? IdempotencyKey = null, string? Reason = null,
    string? ReferenceType = null, Guid? ReferenceId = null)
{
    public static LoyaltyTransactionResponse From(LoyaltyTransaction e) => new(e.Id,
        e.LoyaltyAccountId, e.SaleId, e.PointsDelta, e.TxnType, e.CreatedAt,
        e.BalanceAfter, e.IdempotencyKey, e.Reason, e.ReferenceType, e.ReferenceId);
}
