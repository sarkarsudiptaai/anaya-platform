using Anaya.Shared.Kernel;
using Anaya.Customer.Application.Cqrs;
using Anaya.Customer.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Customer.Application.Queries.LoyaltyAccounts;

/// <summary>
/// Paged loyalty-transaction history for one account, newest first within
/// the deterministic CreatedAt-then-Id order. Transactions are append-only:
/// there is no get-by-id update path, only this history read, filterable by
/// transaction type and by the originating sale.
/// </summary>
public sealed record ListLoyaltyTransactionsQuery(PaginationParams Paging,
    Guid LoyaltyAccountId, string? TxnType, Guid? SaleId)
    : IQuery<PagedResult<LoyaltyTransactionResponse>>;

public sealed class ListLoyaltyTransactionsQueryValidator
    : AbstractValidator<ListLoyaltyTransactionsQuery>
{
    public ListLoyaltyTransactionsQueryValidator()
    {
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
        RuleFor(x => x.LoyaltyAccountId).NotEmpty();
        RuleFor(x => x.TxnType).Must(s => s is null
                or Domain.LoyaltyTransaction.Earn
                or Domain.LoyaltyTransaction.Redeem
                or Domain.LoyaltyTransaction.Adjust)
            .WithMessage("TxnType must be EARN, REDEEM or ADJUST.");
        RuleFor(x => x.SaleId).Must(id => id != Guid.Empty)
            .When(x => x.SaleId.HasValue);
    }
}

public sealed class ListLoyaltyTransactionsQueryHandler
    : IRequestHandler<ListLoyaltyTransactionsQuery,
        Result<PagedResult<LoyaltyTransactionResponse>>>
{
    private readonly ILoyaltyTransactionRepository _transactions;

    public ListLoyaltyTransactionsQueryHandler(ILoyaltyTransactionRepository transactions)
    {
        _transactions = transactions;
    }

    public async Task<Result<PagedResult<LoyaltyTransactionResponse>>> Handle(
        ListLoyaltyTransactionsQuery query, CancellationToken ct)
    {
        var page = await _transactions.ListAsync(t =>
            t.LoyaltyAccountId == query.LoyaltyAccountId
            && (query.TxnType == null || t.TxnType == query.TxnType)
            && (!query.SaleId.HasValue || t.SaleId == query.SaleId.Value),
            query.Paging, ct);
        return Result<PagedResult<LoyaltyTransactionResponse>>.Success(
            new PagedResult<LoyaltyTransactionResponse>(
                page.Items.Select(LoyaltyTransactionResponse.From).ToList(),
                page.Page, page.PageSize, page.Total));
    }
}
