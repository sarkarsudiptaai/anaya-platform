using Anaya.Finance.Application.Cqrs;
using Anaya.Finance.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Finance.Application.Queries.GlAccounts;

/// <summary>
/// Paged GL account list, filterable by status, account type and parent.
/// </summary>
public sealed record ListGlAccountsQuery(PaginationParams Paging, string? Status,
    string? AccountType, Guid? ParentId) : IQuery<PagedResult<GlAccountResponse>>;

public sealed class ListGlAccountsQueryValidator : AbstractValidator<ListGlAccountsQuery>
{
    public ListGlAccountsQueryValidator()
    {
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
        RuleFor(x => x.Status).Must(s => s is null
                or Domain.GlAccount.Active or Domain.GlAccount.Inactive)
            .WithMessage("Status must be ACTIVE or INACTIVE.");
        RuleFor(x => x.AccountType).Must(t => t is null
                or Domain.GlAccount.Asset or Domain.GlAccount.Liability
                or Domain.GlAccount.Equity or Domain.GlAccount.Revenue
                or Domain.GlAccount.Expense)
            .WithMessage("AccountType must be ASSET, LIABILITY, EQUITY, REVENUE or EXPENSE.");
        RuleFor(x => x.ParentId).NotEmpty().When(x => x.ParentId.HasValue);
    }
}

public sealed class ListGlAccountsQueryHandler
    : IRequestHandler<ListGlAccountsQuery, Result<PagedResult<GlAccountResponse>>>
{
    private readonly IGlAccountRepository _accounts;

    public ListGlAccountsQueryHandler(IGlAccountRepository accounts)
    {
        _accounts = accounts;
    }

    public async Task<Result<PagedResult<GlAccountResponse>>> Handle(
        ListGlAccountsQuery query, CancellationToken ct)
    {
        var page = await _accounts.ListAsync(a =>
            (query.Status == null || a.Status == query.Status)
            && (query.AccountType == null || a.AccountType == query.AccountType)
            && (query.ParentId == null || a.ParentId == query.ParentId),
            query.Paging, ct);
        return Result<PagedResult<GlAccountResponse>>.Success(
            new PagedResult<GlAccountResponse>(
                page.Items.Select(GlAccountResponse.From).ToList(),
                page.Page, page.PageSize, page.Total));
    }
}
