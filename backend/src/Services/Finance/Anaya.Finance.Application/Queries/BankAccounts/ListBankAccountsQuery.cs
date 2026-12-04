using Anaya.Finance.Application.Cqrs;
using Anaya.Finance.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Finance.Application.Queries.BankAccounts;

/// <summary>Paged bank account list, filterable by status.</summary>
public sealed record ListBankAccountsQuery(PaginationParams Paging, string? Status)
    : IQuery<PagedResult<BankAccountResponse>>;

public sealed class ListBankAccountsQueryValidator
    : AbstractValidator<ListBankAccountsQuery>
{
    public ListBankAccountsQueryValidator()
    {
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
        RuleFor(x => x.Status).Must(s => s is null
                or Domain.BankAccount.Active or Domain.BankAccount.Inactive)
            .WithMessage("Status must be ACTIVE or INACTIVE.");
    }
}

public sealed class ListBankAccountsQueryHandler
    : IRequestHandler<ListBankAccountsQuery, Result<PagedResult<BankAccountResponse>>>
{
    private readonly IBankAccountRepository _accounts;

    public ListBankAccountsQueryHandler(IBankAccountRepository accounts)
    {
        _accounts = accounts;
    }

    public async Task<Result<PagedResult<BankAccountResponse>>> Handle(
        ListBankAccountsQuery query, CancellationToken ct)
    {
        var page = await _accounts.ListAsync(a =>
            query.Status == null || a.Status == query.Status,
            query.Paging, ct);
        return Result<PagedResult<BankAccountResponse>>.Success(
            new PagedResult<BankAccountResponse>(
                page.Items.Select(BankAccountResponse.From).ToList(),
                page.Page, page.PageSize, page.Total));
    }
}
