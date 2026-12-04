using Anaya.Shared.Kernel;
using Anaya.Customer.Application.Cqrs;
using Anaya.Customer.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Customer.Application.Queries.LoyaltyTiers;

public sealed record ListLoyaltyTiersQuery(PaginationParams Paging)
    : IQuery<PagedResult<LoyaltyTierResponse>>;

public sealed class ListLoyaltyTiersQueryValidator : AbstractValidator<ListLoyaltyTiersQuery>
{
    public ListLoyaltyTiersQueryValidator()
    {
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
    }
}

public sealed class ListLoyaltyTiersQueryHandler
    : IRequestHandler<ListLoyaltyTiersQuery, Result<PagedResult<LoyaltyTierResponse>>>
{
    private readonly ILoyaltyTierRepository _tiers;

    public ListLoyaltyTiersQueryHandler(ILoyaltyTierRepository tiers)
    {
        _tiers = tiers;
    }

    public async Task<Result<PagedResult<LoyaltyTierResponse>>> Handle(
        ListLoyaltyTiersQuery query, CancellationToken ct)
    {
        var page = await _tiers.ListAsync(null, query.Paging, ct);
        return Result<PagedResult<LoyaltyTierResponse>>.Success(
            new PagedResult<LoyaltyTierResponse>(
                page.Items.Select(LoyaltyTierResponse.From).ToList(),
                page.Page, page.PageSize, page.Total));
    }
}
